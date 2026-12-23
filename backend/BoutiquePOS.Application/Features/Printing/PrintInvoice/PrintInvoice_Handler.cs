using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Printing;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Printing.PrintInvoice;

// ---------------------------------------------------------------------------------------------------------------
// W5 slice 3 (W5-03; NR-21; DEC-09 open): printing the SAME posted invoice again, print profiles, test print and a
// manual share.
//   - A print shows the invoice exactly as posted (the saved snapshot); printing changes nothing on the sale.
//   - The first print of an invoice is the Original (copy 1); every later one is a Reprint with the next copy number.
//     A lock per invoice and a unique copy number keep two prints at the same moment from both being the Original.
//   - Only a user who can see the bill's shop can print, reprint, see the print history or share it. Nothing is
//     recorded for a user who may not see the bill.
//   - A print request may carry an Idempotency-Key: sent again, it returns the same copy, recorded once.
//   - Print profile: format (thermal / A4), paper width (80 / 58 mm), receipt footer, and whether a reprint needs a
//     reason, from the counter, shop, entity or group settings; the defaults keep today's behaviour.
//   - Test print: prints a sample marked "TEST PRINT - NOT A BILL" with the profile; recorded in the audit log only.
//   - Share: the user opens WhatsApp (or copies the text) themselves; the server only builds the text and records that
//     a share was opened. Nothing is sent by the server, and no delivery status is claimed.
// ---------------------------------------------------------------------------------------------------------------

public static class PrintErrors
{
    public const string NotFound = "print_not_found";
    public const string Invalid = "print_invalid";
    public const string ReasonRequired = "print_reason_required";
}

public class PrintProfile
{
    /// <summary>"thermal" or "a4".</summary>
    public string DefaultFormat { get; set; } = "thermal";
    /// <summary>"80mm" or "58mm".</summary>
    public string ReceiptWidth { get; set; } = "80mm";
    public string FooterText { get; set; } = string.Empty;
    public bool ReprintReasonRequired { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }
}

public static class PrintProfiles
{
    /// <summary>The profile for a counter (or shop): counter, then shop, then its entity, then the group, then the default.</summary>
    public static async Task<PrintProfile> ResolveAsync(IAppDbContext db, Guid tenantId, Guid? shopId, Guid? counterId, CancellationToken ct)
    {
        var chain = new List<(ConfigLevel Level, Guid ScopeId)>();
        if (counterId is Guid cid) chain.Add((ConfigLevel.Counter, cid));
        if (shopId is Guid sid)
        {
            chain.Add((ConfigLevel.Shop, sid));
            var entity = await db.Shops.AsNoTracking().IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId && s.Id == sid).Select(s => (Guid?)s.LegalEntityId).FirstOrDefaultAsync(ct);
            if (entity is Guid eid) chain.Add((ConfigLevel.LegalEntity, eid));
        }
        chain.Add((ConfigLevel.Group, Guid.Empty));
        var keys = new[] { "print.default_format", "print.receipt_width", "receipt.footer_text", "print.reprint_reason_required" };
        var ids = chain.Select(c => c.ScopeId).ToList();
        var stored = await db.ConfigurationValues.AsNoTracking().IgnoreQueryFilters()
            .Where(v => v.TenantId == tenantId && keys.Contains(v.Key) && v.IsCurrent && ids.Contains(v.ScopeId))
            .Select(v => new { v.Key, v.Level, v.ScopeId, v.Value }).ToListAsync(ct);

        string Value(string key)
        {
            var definition = SettingRegistry.Default.Find(key)!;
            foreach (var (level, scopeId) in chain)
            {
                if (!definition.AllowedLevels.Contains(level)) continue;
                var hit = stored.FirstOrDefault(v => v.Key == key && v.Level == level && v.ScopeId == scopeId);
                if (hit is not null) return hit.Value ?? definition.DefaultValue;
            }
            return definition.DefaultValue;
        }

        return new PrintProfile
        {
            DefaultFormat = Value("print.default_format"),
            ReceiptWidth = Value("print.receipt_width"),
            FooterText = Value("receipt.footer_text"),
            ReprintReasonRequired = Value("print.reprint_reason_required") == "true",
            ShopId = shopId,
            CounterId = counterId,
        };
    }

    /// <summary>The place the user prints from: their open shift's counter and shop, else the given shop.</summary>
    public static async Task<(Guid? ShopId, Guid? CounterId)> PlaceAsync(IAppDbContext db, Guid tenantId, Guid userId, Guid? fallbackShop, Guid? fallbackCounter, CancellationToken ct)
    {
        var shift = await db.Shifts.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.CashierUserId == userId && s.Status == ShiftStatus.Open)
            .OrderByDescending(s => s.OpenedAt)
            .Select(s => new { s.ShopId, s.CounterId })
            .FirstOrDefaultAsync(ct);
        return shift is not null && shift.ShopId is not null ? (shift.ShopId, shift.CounterId) : (fallbackShop, fallbackCounter);
    }
}

// =================================================================================================================
// Print or reprint a posted invoice
// =================================================================================================================

public class PrintInvoice_Command : IRequest<Result<PrintInvoice_Response>>
{
    public Guid SaleId { get; set; }
    /// <summary>"Thermal" (80 or 58 mm, from the profile) or "A4".</summary>
    public string ReceiptFormat { get; set; } = "Thermal";
    /// <summary>Why a copy is printed again (required for a reprint when the owner's setting says so).</summary>
    public string? Reason { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class PrintInvoice_Response
{
    public Guid PrintLogId { get; set; }
    public string PrintType { get; set; } = "Original";
    public int CopyNumber { get; set; }
    public string ReceiptFormat { get; set; } = "Thermal";
    public PrintProfile Profile { get; set; } = new();
    public GetGstInvoice_Response Invoice { get; set; } = null!;
}

public class PrintInvoice_Handler : IRequestHandler<PrintInvoice_Command, Result<PrintInvoice_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PrintInvoice_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<PrintInvoice_Response>> Handle(PrintInvoice_Command command, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<PrintInvoice_Response> Fail(string m, string c) => Result<PrintInvoice_Response>.Failure(m, c);

        var format = string.Equals(command.ReceiptFormat, "A4", StringComparison.OrdinalIgnoreCase) ? "A4"
            : string.Equals(command.ReceiptFormat, "Thermal", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(command.ReceiptFormat) ? "Thermal"
            : null;
        if (format is null) return Fail("Print as Thermal or A4.", PrintErrors.Invalid);
        var reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        if (reason is { Length: > 200 }) return Fail("Keep the reason under 200 characters.", PrintErrors.Invalid);

        // Who may see the bill is checked before anything is recorded.
        var sale = await _db.Sales.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Id == command.SaleId)
            .Select(s => new { s.Id, s.ShopId, s.CounterId, InvoiceId = s.Invoice != null ? (Guid?)s.Invoice.Id : null, Number = s.Invoice != null ? s.Invoice.InvoiceNumber : null })
            .FirstOrDefaultAsync(ct);
        if (sale is null || !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, sale.ShopId, ct))
            return Fail("Invoice not found for this sale.", PrintErrors.NotFound);
        if (sale.InvoiceId is not Guid invoiceId)
            return Fail("Invoice not found for this sale.", PrintErrors.NotFound);

        var invoice = await new GetGstInvoice_Handler(_db, _tenant, _user).Handle(new GetGstInvoice_Query { SaleId = sale.Id }, ct);
        if (!invoice.IsSuccess) return Fail(invoice.Error!, PrintErrors.NotFound);

        var (shopId, counterId) = await PrintProfiles.PlaceAsync(_db, tenantId, _user.UserId, sale.ShopId, sale.CounterId, ct);
        var profile = await PrintProfiles.ResolveAsync(_db, tenantId, shopId, counterId, ct);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<PrintStored>(
            _db, tenantId, command.OperationKey, OperationJournal.InvoicePrint, OperationClaim.Fingerprint(command), ct);
        if (claimError is not null) return Fail(claimError, OperationClaim.KeyConflict);
        if (replay)
        {
            // The same request again: the same copy, recorded once, shown from the posted invoice.
            return Result<PrintInvoice_Response>.Success(new PrintInvoice_Response
            {
                PrintLogId = stored!.PrintLogId, PrintType = stored.PrintType, CopyNumber = stored.CopyNumber,
                ReceiptFormat = stored.ReceiptFormat, Profile = profile, Invoice = invoice.Data!,
            });
        }

        var lockKey = $"invoiceprint:{tenantId}:{invoiceId}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var earlier = await _db.InvoicePrintLogs.AsNoTracking().CountAsync(p => p.TenantId == tenantId && p.InvoiceId == invoiceId, ct);
        var printType = earlier > 0 ? "Reprint" : "Original";
        if (printType == "Reprint" && profile.ReprintReasonRequired && reason is null)
            return Fail("Type why this invoice is printed again.", PrintErrors.ReasonRequired);

        var now = DateTime.UtcNow;
        var log = new InvoicePrintLog
        {
            TenantId = tenantId, InvoiceId = invoiceId, PrintedByUserId = _user.UserId, PrintedAt = now, CreatedAt = now,
            PrintType = printType, ReceiptFormat = format, CopyNumber = earlier + 1, Reason = reason,
            ShopId = shopId, CounterId = counterId,
        };
        _db.InvoicePrintLogs.Add(log);
        _audit.LogInTransaction(printType == "Reprint" ? AuditAction.InvoiceReprinted : AuditAction.InvoicePrinted, "Invoice",
            $"Invoice {sale.Number} printed ({format}), copy {log.CopyNumber}{(reason is null ? "" : $": {reason}")}.", invoiceId);
        await _db.SaveChangesAsync(ct);
        var result = new PrintStored { PrintLogId = log.Id, PrintType = printType, CopyNumber = log.CopyNumber.Value, ReceiptFormat = format };
        await OperationClaim.StoreAsync(_db, tenantId, command.OperationKey, result, ct);
        if (tx is not null) await tx.CommitAsync(ct);

        return Result<PrintInvoice_Response>.Success(new PrintInvoice_Response
        {
            PrintLogId = log.Id, PrintType = printType, CopyNumber = result.CopyNumber, ReceiptFormat = format,
            Profile = profile, Invoice = invoice.Data!,
        });
    }

    public class PrintStored
    {
        public Guid PrintLogId { get; set; }
        public string PrintType { get; set; } = string.Empty;
        public int CopyNumber { get; set; }
        public string ReceiptFormat { get; set; } = string.Empty;
    }
}

// =================================================================================================================
// Print profile, test print and share
// =================================================================================================================

public class GetPrintProfile_Query : IRequest<Result<PrintProfile>>
{
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }
}

public class GetPrintProfile_Handler : IRequestHandler<GetPrintProfile_Query, Result<PrintProfile>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetPrintProfile_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<PrintProfile>> Handle(GetPrintProfile_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var (shopId, counterId) = await PrintProfiles.PlaceAsync(_db, tenantId, _user.UserId, q.ShopId, q.CounterId, ct);
        if (shopId is Guid sid && !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, sid, ct))
            return Result<PrintProfile>.Failure("You cannot see that shop.", PrintErrors.NotFound);
        if (counterId is Guid cid && shopId is Guid shop
            && !await _db.Counters.AsNoTracking().AnyAsync(c => c.TenantId == tenantId && c.Id == cid && c.ShopId == shop, ct))
            counterId = null;
        return Result<PrintProfile>.Success(await PrintProfiles.ResolveAsync(_db, tenantId, shopId, counterId, ct));
    }
}

public class TestPrint_Command : IRequest<Result<TestPrint_Response>>
{
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }
    /// <summary>"Thermal" or "A4".</summary>
    public string Format { get; set; } = "Thermal";
}

public class TestPrint_Response
{
    public PrintProfile Profile { get; set; } = new();
    public string Format { get; set; } = "Thermal";
    public DateTime PrintedAt { get; set; }
    public string ShopLabel { get; set; } = string.Empty;
    public string PrintedBy { get; set; } = string.Empty;
}

public class TestPrint_Handler : IRequestHandler<TestPrint_Command, Result<TestPrint_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public TestPrint_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<TestPrint_Response>> Handle(TestPrint_Command c, CancellationToken ct)
    {
        var format = string.Equals(c.Format, "A4", StringComparison.OrdinalIgnoreCase) ? "A4"
            : string.Equals(c.Format, "Thermal", StringComparison.OrdinalIgnoreCase) ? "Thermal" : null;
        if (format is null) return Result<TestPrint_Response>.Failure("Print as Thermal or A4.", PrintErrors.Invalid);
        var profile = await new GetPrintProfile_Handler(_db, _tenant, _user).Handle(new GetPrintProfile_Query { ShopId = c.ShopId, CounterId = c.CounterId }, ct);
        if (!profile.IsSuccess) return Result<TestPrint_Response>.Failure(profile.Error!, profile.Code!);
        var tenantId = _tenant.TenantId;
        var shop = profile.Data!.ShopId is Guid sid
            ? await _db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && s.Id == sid).Select(s => s.Code + " · " + s.Name).FirstOrDefaultAsync(ct)
            : null;
        var who = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        await _audit.LogAsync(AuditAction.PrintTested, "Printer",
            $"Test print ({format}, {profile.Data.ReceiptWidth}) at {shop ?? "this business"}.", profile.Data.CounterId ?? profile.Data.ShopId, ct);
        return Result<TestPrint_Response>.Success(new TestPrint_Response
        {
            Profile = profile.Data, Format = format, PrintedAt = DateTime.UtcNow, ShopLabel = shop ?? string.Empty, PrintedBy = who ?? string.Empty,
        });
    }
}

public class ShareInvoice_Command : IRequest<Result<ShareInvoice_Response>>
{
    public Guid SaleId { get; set; }
    /// <summary>"whatsapp" or "copy".</summary>
    public string Channel { get; set; } = "whatsapp";
}

public class ShareInvoice_Response
{
    public string Text { get; set; } = string.Empty;
    /// <summary>The customer's mobile with the country code (91...), when the bill has a 10-digit mobile; else empty.</summary>
    public string Phone { get; set; } = string.Empty;
    public string InvoiceNumber { get; set; } = string.Empty;
}

public class ShareInvoice_Handler : IRequestHandler<ShareInvoice_Command, Result<ShareInvoice_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public ShareInvoice_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<ShareInvoice_Response>> Handle(ShareInvoice_Command c, CancellationToken ct)
    {
        var channel = (c.Channel ?? "").Trim().ToLowerInvariant();
        if (channel is not ("whatsapp" or "copy"))
            return Result<ShareInvoice_Response>.Failure("Share by WhatsApp or copy the text.", PrintErrors.Invalid);
        var tenantId = _tenant.TenantId;
        var sale = await _db.Sales.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Id == c.SaleId && s.Invoice != null)
            .Select(s => new
            {
                s.ShopId, s.VoidedAt, s.GrandTotal, InvoiceId = s.Invoice!.Id, s.Invoice.InvoiceNumber, s.Invoice.InvoiceDate,
                Seller = s.Invoice.LegalBusinessNameSnapshot, Mobile = s.Invoice.CustomerMobileSnapshot,
            })
            .FirstOrDefaultAsync(ct);
        if (sale is null || !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, sale.ShopId, ct))
            return Result<ShareInvoice_Response>.Failure("Invoice not found for this sale.", PrintErrors.NotFound);

        var digits = new string((sale.Mobile ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length == 12 && digits.StartsWith("91")) digits = digits[2..];
        var phone = digits.Length == 10 ? "91" + digits : string.Empty;
        var seller = string.IsNullOrWhiteSpace(sale.Seller) ? "our shop" : sale.Seller;
        var text = sale.VoidedAt is not null
            ? $"Invoice {sale.InvoiceNumber} dated {sale.InvoiceDate:dd-MM-yyyy} from {seller} was cancelled."
            : $"Invoice {sale.InvoiceNumber} dated {sale.InvoiceDate:dd-MM-yyyy} from {seller}. Total: Rs {sale.GrandTotal:0.00}. Thank you.";

        await _audit.LogAsync(AuditAction.InvoiceShareOpened, "Invoice",
            $"Share of invoice {sale.InvoiceNumber} opened ({channel}){(phone.Length > 0 ? " for the bill's mobile" : "")}; nothing is sent by the system.", sale.InvoiceId, ct);
        return Result<ShareInvoice_Response>.Success(new ShareInvoice_Response { Text = text, Phone = phone, InvoiceNumber = sale.InvoiceNumber });
    }
}

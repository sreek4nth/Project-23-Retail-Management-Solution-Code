using System.Security.Cryptography;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Finance;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Payments;

// ---------------------------------------------------------------------------------------------------------------
// W5 slice 0 (W4 review 5.4, GAP-W4-001; ADM-11, CTL-03): a shop's static UPI QR picture issued by its bank.
//   - Only the owner uploads or removes it, for one shop; it is kept with the shop and its legal entity.
//   - The owner must confirm the UPI ID on the picture: it must be the shop's UPI ID setting (payments.upi_payee_vpa).
//     The cashier sees the picture only while that setting is still the same UPI ID, always with the UPI ID and
//     payee name written next to it.
//   - Only PNG or JPEG, at most 300 KB, 150 to 2500 pixels a side; the file type and size are read from the bytes.
//   - Showing a picture checks no payment. No gateway, no bank link, no new package.
// ---------------------------------------------------------------------------------------------------------------

public static class UpiQrErrors
{
    public const string Invalid = "upi_qr_invalid";
    public const string Forbidden = "upi_qr_forbidden";
    public const string NotFound = "upi_qr_not_found";
    public const string NoPayee = "upi_qr_no_payee";
    public const string PayeeMismatch = "upi_qr_payee_mismatch";
}

public static class UpiQrImageCheck
{
    public const int MaxBytes = 300 * 1024;
    public const int MinSide = 150;
    public const int MaxSide = 2500;

    /// <summary>Reads the picture type and size from the bytes; null with a reason when it is not accepted.</summary>
    public static (string? ContentType, int Width, int Height, string? Error) Inspect(byte[] bytes)
    {
        if (bytes.Length == 0) return (null, 0, 0, "Choose a picture file.");
        if (bytes.Length > MaxBytes) return (null, 0, 0, "The picture is too large: at most 300 KB.");
        string? type = null; int w = 0, h = 0;
        if (bytes.Length > 24 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A
            && bytes[12] == (byte)'I' && bytes[13] == (byte)'H' && bytes[14] == (byte)'D' && bytes[15] == (byte)'R')
        {
            type = "image/png";
            w = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            h = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        }
        else if (bytes.Length > 4 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            var i = 2;
            while (i + 9 < bytes.Length)
            {
                if (bytes[i] != 0xFF) { i++; continue; }
                var marker = bytes[i + 1];
                if (marker == 0xFF) { i++; continue; }
                if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { i += 2; continue; }
                var length = (bytes[i + 2] << 8) | bytes[i + 3];
                if (length < 2) break;
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    h = (bytes[i + 5] << 8) | bytes[i + 6];
                    w = (bytes[i + 7] << 8) | bytes[i + 8];
                    type = "image/jpeg";
                    break;
                }
                i += 2 + length;
            }
            if (type is null) return (null, 0, 0, "The JPEG picture could not be read. Save it again as PNG or JPEG.");
        }
        else return (null, 0, 0, "Only a PNG or JPEG picture is accepted.");
        if (w < MinSide || h < MinSide || w > MaxSide || h > MaxSide)
            return (null, 0, 0, $"The picture must be {MinSide} to {MaxSide} pixels wide and high (this one is {w} x {h}).");
        return (type, w, h, null);
    }
}

public class UpiQrItem
{
    public Guid ShopId { get; set; }
    /// <summary>The shop's UPI ID setting now (empty = none).</summary>
    public string CurrentVpa { get; set; } = string.Empty;
    public string CurrentName { get; set; } = string.Empty;
    public bool HasPicture { get; set; }
    /// <summary>The picture was uploaded for the UPI ID that is set now. Only then is it shown at the counter.</summary>
    public bool MatchesCurrent { get; set; }
    public string? PictureVpa { get; set; }
    public string? PictureName { get; set; }
    public string? ImageDataUrl { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTime? UploadedAt { get; set; }
    public string? UploadedBy { get; set; }
}

internal static class UpiQrRead
{
    public static async Task<UpiQrItem> ForShopAsync(IAppDbContext db, Guid tenantId, Guid shopId, bool includeUnmatched, CancellationToken ct)
    {
        var vpa = (await ShopSettings.ValueAsync(db, tenantId, shopId, "payments.upi_payee_vpa", ct) ?? string.Empty).Trim();
        var name = (await ShopSettings.ValueAsync(db, tenantId, shopId, "payments.upi_payee_name", ct) ?? string.Empty).Trim();
        var item = new UpiQrItem { ShopId = shopId, CurrentVpa = vpa, CurrentName = name };
        var pic = await db.UpiQrImages.AsNoTracking().IgnoreQueryFilters()
            .Where(q => q.TenantId == tenantId && q.ShopId == shopId && q.IsCurrent).FirstOrDefaultAsync(ct);
        if (pic is null) return item;
        item.HasPicture = true;
        item.MatchesCurrent = vpa.Length > 0 && string.Equals(pic.PayeeVpa, vpa, StringComparison.OrdinalIgnoreCase);
        item.PictureVpa = pic.PayeeVpa;
        item.PictureName = pic.PayeeName;
        item.UploadedAt = pic.UploadedAt;
        item.UploadedBy = await db.Users.AsNoTracking().IgnoreQueryFilters()
            .Where(u => u.Id == pic.UploadedByUserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        if (item.MatchesCurrent || includeUnmatched)
        {
            item.ImageDataUrl = $"data:{pic.ContentType};base64,{Convert.ToBase64String(pic.Content)}";
            item.Width = pic.Width;
            item.Height = pic.Height;
        }
        return item;
    }
}

// GET: anyone who can sell at the shop (the counter) or an owner/manager who can see it.
public class GetUpiQr_Query : IRequest<Result<UpiQrItem>>
{
    public Guid ShopId { get; set; }
}

public class GetUpiQr_Handler : IRequestHandler<GetUpiQr_Query, Result<UpiQrItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetUpiQr_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<UpiQrItem>> Handle(GetUpiQr_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var allowed = await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, request.ShopId, ShopCapability.Sell, ct)
                      || (RoleNames.IsManagerOrAbove(_user.Role)
                          && await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, request.ShopId, ShopCapability.ManageStock, ct));
        if (!allowed) return Result<UpiQrItem>.Failure("You cannot see this shop's UPI details.", UpiQrErrors.Forbidden);
        var isOwner = _user.Role == nameof(UserRole.BoutiqueOwner) || _user.Role == nameof(UserRole.SuperAdmin);
        return Result<UpiQrItem>.Success(await UpiQrRead.ForShopAsync(_db, tenantId, request.ShopId, isOwner, ct));
    }
}

// PUT: owner only. The owner confirms the UPI ID printed on the picture; it must be the shop's UPI ID setting.
public class SetUpiQr_Command : IRequest<Result<UpiQrItem>>
{
    public Guid ShopId { get; set; }
    public string ImageBase64 { get; set; } = string.Empty;
    public string ConfirmPayeeVpa { get; set; } = string.Empty;
}

public class SetUpiQr_Handler : IRequestHandler<SetUpiQr_Command, Result<UpiQrItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public SetUpiQr_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<UpiQrItem>> Handle(SetUpiQr_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<UpiQrItem> Fail(string message, string code) => Result<UpiQrItem>.Failure(message, code);
        if (_user.Role != nameof(UserRole.BoutiqueOwner))
            return Fail("Only the owner can set a shop's UPI QR picture.", UpiQrErrors.Forbidden);
        var shop = await _db.Shops.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.Id == request.ShopId && s.IsActive)
            .Select(s => new { s.Id, s.LegalEntityId, s.Code }).FirstOrDefaultAsync(ct);
        if (shop is null) return Fail("Shop not found.", UpiQrErrors.NotFound);

        var vpa = (await ShopSettings.ValueAsync(_db, tenantId, shop.Id, "payments.upi_payee_vpa", ct) ?? string.Empty).Trim();
        var name = (await ShopSettings.ValueAsync(_db, tenantId, shop.Id, "payments.upi_payee_name", ct) ?? string.Empty).Trim();
        if (vpa.Length == 0)
            return Fail("Set the shop's UPI ID in Settings first; the picture is shown with it.", UpiQrErrors.NoPayee);
        if (!string.Equals(vpa, (request.ConfirmPayeeVpa ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
            return Fail($"Type the UPI ID printed on the picture. It must be this shop's UPI ID ({vpa}).", UpiQrErrors.PayeeMismatch);

        var text = (request.ImageBase64 ?? string.Empty).Trim();
        var comma = text.IndexOf(',');
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0) text = text[(comma + 1)..];
        if (text.Length > (UpiQrImageCheck.MaxBytes / 3 + 2) * 4) return Fail("The picture is too large: at most 300 KB.", UpiQrErrors.Invalid);
        byte[] bytes;
        try { bytes = Convert.FromBase64String(text); }
        catch (FormatException) { return Fail("The picture could not be read.", UpiQrErrors.Invalid); }
        var (type, width, height, error) = UpiQrImageCheck.Inspect(bytes);
        if (error is not null) return Fail(error, UpiQrErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var now = DateTime.UtcNow;
        var lockKey = $"upiqr:{tenantId}:{shop.Id}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        await _db.UpiQrImages.IgnoreQueryFilters()
            .Where(q => q.TenantId == tenantId && q.ShopId == shop.Id && q.IsCurrent)
            .ExecuteUpdateAsync(u => u.SetProperty(q => q.IsCurrent, false).SetProperty(q => q.RemovedAt, now)
                .SetProperty(q => q.RemovedByUserId, _user.UserId).SetProperty(q => q.RemovedReason, "Replaced by a new picture"), ct);
        var row = new UpiQrImage
        {
            TenantId = tenantId, ShopId = shop.Id, LegalEntityId = shop.LegalEntityId, ContentType = type!, Content = bytes,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), Width = width, Height = height,
            PayeeVpa = vpa, PayeeName = name.Length == 0 ? null : name, UploadedByUserId = _user.UserId, UploadedAt = now, IsCurrent = true,
        };
        _db.UpiQrImages.Add(row);
        _audit.LogInTransaction(AuditAction.UpiQrChanged, "UpiQrImage",
            $"UPI QR picture set for shop {shop.Code}: {vpa}{(name.Length == 0 ? "" : $" ({name})")}, {type}, {width}x{height}, sha256 {row.Sha256[..12]}.", row.Id);
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<UpiQrItem>.Success(await UpiQrRead.ForShopAsync(_db, tenantId, shop.Id, true, ct));
    }
}

// DELETE: owner only, with a reason. The row is kept as history.
public class RemoveUpiQr_Command : IRequest<Result<UpiQrItem>>
{
    public Guid ShopId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class RemoveUpiQr_Handler : IRequestHandler<RemoveUpiQr_Command, Result<UpiQrItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RemoveUpiQr_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<UpiQrItem>> Handle(RemoveUpiQr_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (_user.Role != nameof(UserRole.BoutiqueOwner))
            return Result<UpiQrItem>.Failure("Only the owner can remove a shop's UPI QR picture.", UpiQrErrors.Forbidden);
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length < 3 || reason.Length > 200)
            return Result<UpiQrItem>.Failure("Give the reason (3 to 200 letters).", UpiQrErrors.Invalid);
        var row = await _db.UpiQrImages.IgnoreQueryFilters()
            .FirstOrDefaultAsync(q => q.TenantId == tenantId && q.ShopId == request.ShopId && q.IsCurrent, ct);
        if (row is null) return Result<UpiQrItem>.Failure("This shop has no UPI QR picture.", UpiQrErrors.NotFound);
        row.IsCurrent = false;
        row.RemovedAt = DateTime.UtcNow;
        row.RemovedByUserId = _user.UserId;
        row.RemovedReason = reason;
        row.UpdatedAt = row.RemovedAt;
        _audit.LogInTransaction(AuditAction.UpiQrChanged, "UpiQrImage", $"UPI QR picture removed: {reason}.", row.Id);
        await _db.SaveChangesAsync(ct);
        return Result<UpiQrItem>.Success(await UpiQrRead.ForShopAsync(_db, tenantId, request.ShopId, true, ct));
    }
}

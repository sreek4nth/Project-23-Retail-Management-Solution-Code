using BoutiquePOS.Application.Features.Payments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5 slice 0 (W4 review 5.4, GAP-W4-001): a shop's static, bank-issued UPI QR picture.
//   - only the owner sets or removes it; a manager or cashier is refused;
//   - the shop must have a UPI ID set, and the owner must confirm that UPI ID (the one printed on the picture);
//   - only PNG/JPEG, at most 300 KB, 150 to 2500 pixels a side, read from the bytes (a renamed file is refused);
//   - the counter sees it with the UPI ID and payee name, only while the setting is still that UPI ID;
//   - a new picture or a removal keeps the old row as history; the picture is kept with the shop and its entity.
// SYNTHETIC entities, shops, people and UPI IDs only. Showing a picture verifies no payment.
public class W5_UpiQr_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Only the header is read, so a header with the size is enough for the check.
    internal static byte[] Png(int width, int height, int totalBytes = 64)
    {
        var b = new byte[Math.Max(totalBytes, 33)];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        b[16] = (byte)(width >> 24); b[17] = (byte)(width >> 16); b[18] = (byte)(width >> 8); b[19] = (byte)width;
        b[20] = (byte)(height >> 24); b[21] = (byte)(height >> 16); b[22] = (byte)(height >> 8); b[23] = (byte)height;
        return b;
    }

    internal static byte[] Jpeg(int width, int height) => new byte[]
    {
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0,
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1,
        0xFF, 0xD9,
    };

    [Fact]
    public void Only_a_png_or_jpeg_of_a_bounded_size_is_accepted()
    {
        Assert.Equal(("image/png", 300, 300), Pick(UpiQrImageCheck.Inspect(Png(300, 300))));
        Assert.Equal(("image/jpeg", 400, 500), Pick(UpiQrImageCheck.Inspect(Jpeg(400, 500))));
        Assert.NotNull(UpiQrImageCheck.Inspect(Png(100, 300)).Error);                        // too small
        Assert.NotNull(UpiQrImageCheck.Inspect(Png(3000, 3000)).Error);                      // too large in pixels
        Assert.NotNull(UpiQrImageCheck.Inspect(Png(300, 300, 301 * 1024)).Error);            // too many bytes
        Assert.NotNull(UpiQrImageCheck.Inspect("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()).Error);   // not PNG/JPEG
        Assert.NotNull(UpiQrImageCheck.Inspect(Array.Empty<byte>()).Error);

        static (string?, int, int) Pick((string? Type, int W, int H, string? Error) r)
        {
            Assert.Null(r.Error);
            return (r.Type, r.W, r.H);
        }
    }

    [PostgreSqlC1Fact]
    public async Task The_owner_sets_the_picture_for_the_confirmed_upi_id_and_the_counter_sees_it_only_while_it_matches()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w5-0-qr-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var manager = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var cashier = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var otherCashier = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        Guid shopA, shopB, entityA;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (manager, "Demo Manager", UserRole.StoreManager), (cashier, "Shop A Cashier", UserRole.Cashier), (otherCashier, "Shop B Cashier", UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
            var a = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
            var sa = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "QA", Name = "Synthetic shop A" };
            var sb = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "QB", Name = "Synthetic shop B" };
            seed.LegalEntities.Add(a);
            seed.Shops.AddRange(sa, sb);
            seed.UserShopGrants.AddRange(
                new UserShopGrant { TenantId = tid, UserId = cashier.UserId, ShopId = sa.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId },
                new UserShopGrant { TenantId = tid, UserId = otherCashier.UserId, ShopId = sb.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId },
                new UserShopGrant { TenantId = tid, UserId = manager.UserId, ShopId = sa.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId });
            await seed.SaveChangesAsync();
            (shopA, shopB, entityA) = (sa.Id, sb.Id, a.Id);
        }
        await using var db = new BoutiqueDbContext(options, tenant);
        var png = Convert.ToBase64String(Png(320, 320));
        Task<BoutiquePOS.Application.Common.Result<UpiQrItem>> Set(As who, Guid shop, string confirm, string image)
        {
            db.ChangeTracker.Clear();
            return new SetUpiQr_Handler(db, tenant, who, new NoAudit()).Handle(new SetUpiQr_Command { ShopId = shop, ConfirmPayeeVpa = confirm, ImageBase64 = image }, default);
        }
        Task<BoutiquePOS.Application.Common.Result<UpiQrItem>> Get(As who, Guid shop)
        {
            db.ChangeTracker.Clear();
            return new GetUpiQr_Handler(db, tenant, who).Handle(new GetUpiQr_Query { ShopId = shop }, default);
        }
        async Task SetVpa(string value, int version)
        {
            db.ChangeTracker.Clear();
            await db.ConfigurationValues.IgnoreQueryFilters().Where(v => v.TenantId == tid && v.Key == "payments.upi_payee_vpa" && v.IsCurrent)
                .ExecuteUpdateAsync(u => u.SetProperty(v => v.IsCurrent, false));
            db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "payments.upi_payee_vpa", Level = ConfigLevel.Shop, ScopeId = shopA, Value = value, Version = version, IsCurrent = true, ChangedByUserId = owner.UserId });
            await db.SaveChangesAsync();
        }

        // No UPI ID yet: refused. Manager and cashier are refused.
        Assert.Equal(UpiQrErrors.NoPayee, (await Set(owner, shopA, "", png)).Code);
        await SetVpa("syntheticshop@okbank", 1);
        Assert.Equal(UpiQrErrors.Forbidden, (await Set(manager, shopA, "syntheticshop@okbank", png)).Code);
        Assert.Equal(UpiQrErrors.Forbidden, (await Set(cashier, shopA, "syntheticshop@okbank", png)).Code);
        // The owner must confirm the UPI ID on the picture; a wrong one or a non-picture is refused.
        Assert.Equal(UpiQrErrors.PayeeMismatch, (await Set(owner, shopA, "someoneelse@okbank", png)).Code);
        Assert.Equal(UpiQrErrors.Invalid, (await Set(owner, shopA, "syntheticshop@okbank", Convert.ToBase64String("<svg/>"u8.ToArray()))).Code);
        Assert.Equal(0, await db.UpiQrImages.IgnoreQueryFilters().CountAsync(q => q.TenantId == tid));

        var set = await Set(owner, shopA, "SyntheticShop@okbank", "data:image/png;base64," + png);
        Assert.True(set.IsSuccess, set.Error);
        Assert.True(set.Data!.MatchesCurrent);
        db.ChangeTracker.Clear();
        var row = await db.UpiQrImages.IgnoreQueryFilters().SingleAsync(q => q.TenantId == tid && q.IsCurrent);
        Assert.Equal((shopA, entityA, "syntheticshop@okbank", "image/png", 320, 320), (row.ShopId, row.LegalEntityId, row.PayeeVpa, row.ContentType, row.Width, row.Height));
        Assert.Equal(64, row.Sha256.Length);

        // The counter at shop A sees the picture with the UPI ID; the shop B cashier cannot see shop A.
        var counter = await Get(cashier, shopA);
        Assert.True(counter.IsSuccess, counter.Error);
        Assert.Equal(("syntheticshop@okbank", true), (counter.Data!.CurrentVpa, counter.Data.MatchesCurrent));
        Assert.StartsWith("data:image/png;base64,", counter.Data.ImageDataUrl);
        Assert.Equal(UpiQrErrors.Forbidden, (await Get(otherCashier, shopA)).Code);
        Assert.Null((await Get(otherCashier, shopB)).Data!.ImageDataUrl);                // shop B has none

        // The UPI ID setting changes: the old picture is no longer shown at the counter (the owner still sees it, marked).
        await SetVpa("newshop@okbank", 2);
        var afterChange = await Get(cashier, shopA);
        Assert.Equal((true, false), (afterChange.Data!.HasPicture, afterChange.Data.MatchesCurrent));
        Assert.Null(afterChange.Data.ImageDataUrl);
        Assert.NotNull((await Get(owner, shopA)).Data!.ImageDataUrl);

        // A new picture replaces it; the old one stays as history. Removal needs a reason and also keeps the row.
        var replaced = await Set(owner, shopA, "newshop@okbank", Convert.ToBase64String(Jpeg(400, 400)));
        Assert.True(replaced.IsSuccess, replaced.Error);
        db.ChangeTracker.Clear();
        Assert.Equal((2, 1), (await db.UpiQrImages.IgnoreQueryFilters().CountAsync(q => q.TenantId == tid),
                              await db.UpiQrImages.IgnoreQueryFilters().CountAsync(q => q.TenantId == tid && q.IsCurrent)));
        db.ChangeTracker.Clear();
        Assert.Equal(UpiQrErrors.Forbidden, (await new RemoveUpiQr_Handler(db, tenant, manager, new NoAudit()).Handle(new RemoveUpiQr_Command { ShopId = shopA, Reason = "Bank changed" }, default)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(UpiQrErrors.Invalid, (await new RemoveUpiQr_Handler(db, tenant, owner, new NoAudit()).Handle(new RemoveUpiQr_Command { ShopId = shopA, Reason = "" }, default)).Code);
        db.ChangeTracker.Clear();
        var removed = await new RemoveUpiQr_Handler(db, tenant, owner, new NoAudit()).Handle(new RemoveUpiQr_Command { ShopId = shopA, Reason = "Bank account closed" }, default);
        Assert.True(removed.IsSuccess, removed.Error);
        Assert.False(removed.Data!.HasPicture);
        db.ChangeTracker.Clear();
        Assert.Equal((2, 0), (await db.UpiQrImages.IgnoreQueryFilters().CountAsync(q => q.TenantId == tid),
                              await db.UpiQrImages.IgnoreQueryFilters().CountAsync(q => q.TenantId == tid && q.IsCurrent)));
    }
}

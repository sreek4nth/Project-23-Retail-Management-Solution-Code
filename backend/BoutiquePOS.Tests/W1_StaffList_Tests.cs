using System.Reflection;
using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Controllers;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 4c: the staff list is owner-only and shows only active managers and cashiers of the same group.
public class W1_StaffList_Tests
{
    [Fact]
    public void Staff_list_endpoint_is_owner_only()
    {
        var method = typeof(OrganizationController).GetMethod(nameof(OrganizationController.ListStaff))!;
        Assert.Equal(PolicyNames.RequireOwner, method.GetCustomAttribute<AuthorizeAttribute>()!.Policy);
    }

    [PostgreSqlC1Fact]
    public async Task Lists_only_active_staff_of_the_same_group()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-staff-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        User NewUser(Guid group, UserRole role, string name, bool active = true) => new()
        {
            TenantId = group, Role = role, FullName = name, IsActive = active, PasswordHash = "x",
            Email = $"{Guid.NewGuid():N}@w1-staff.example",
        };
        db.Users.AddRange(
            NewUser(tenantId, UserRole.BoutiqueOwner, "Owner"),
            NewUser(tenantId, UserRole.StoreManager, "B Manager"),
            NewUser(tenantId, UserRole.Cashier, "A Cashier"),
            NewUser(tenantId, UserRole.Cashier, "Left the shop", active: false),
            NewUser(Guid.NewGuid(), UserRole.Cashier, "Other group"));
        await db.SaveChangesAsync();

        var result = await new ListStaff_Handler(db, tenant).Handle(new ListStaff_Query(), default);

        Assert.Equal(new[] { "A Cashier", "B Manager" }, result.Data!.Select(s => s.FullName).ToArray());
    }
}
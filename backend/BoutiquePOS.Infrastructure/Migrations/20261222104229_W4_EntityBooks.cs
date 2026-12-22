using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W4_EntityBooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LegalEntityId",
                table: "supplier_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "supplier_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LegalEntityId",
                table: "supplier_ledgers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "supplier_ledgers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LegalEntityId",
                table: "customer_ledgers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "customer_ledgers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LegalEntityId",
                table: "customer_collections",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "customer_collections",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_supplier_payments_TenantId_LegalEntityId",
                table: "supplier_payments",
                columns: new[] { "TenantId", "LegalEntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_ledgers_TenantId_LegalEntityId_SupplierId",
                table: "supplier_ledgers",
                columns: new[] { "TenantId", "LegalEntityId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_ledgers_TenantId_LegalEntityId_CustomerId",
                table: "customer_ledgers",
                columns: new[] { "TenantId", "LegalEntityId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_TenantId_LegalEntityId",
                table: "customer_collections",
                columns: new[] { "TenantId", "LegalEntityId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_supplier_payments_TenantId_LegalEntityId",
                table: "supplier_payments");

            migrationBuilder.DropIndex(
                name: "IX_supplier_ledgers_TenantId_LegalEntityId_SupplierId",
                table: "supplier_ledgers");

            migrationBuilder.DropIndex(
                name: "IX_customer_ledgers_TenantId_LegalEntityId_CustomerId",
                table: "customer_ledgers");

            migrationBuilder.DropIndex(
                name: "IX_customer_collections_TenantId_LegalEntityId",
                table: "customer_collections");

            migrationBuilder.DropColumn(
                name: "LegalEntityId",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "LegalEntityId",
                table: "supplier_ledgers");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "supplier_ledgers");

            migrationBuilder.DropColumn(
                name: "LegalEntityId",
                table: "customer_ledgers");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "customer_ledgers");

            migrationBuilder.DropColumn(
                name: "LegalEntityId",
                table: "customer_collections");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "customer_collections");
        }
    }
}

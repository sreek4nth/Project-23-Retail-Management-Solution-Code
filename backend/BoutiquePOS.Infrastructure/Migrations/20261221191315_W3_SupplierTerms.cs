using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W3_SupplierTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CashDiscountDays",
                table: "Suppliers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CashDiscountPercent",
                table: "Suppliers",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CreditDays",
                table: "Suppliers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "CashDiscountUntil",
                table: "supplier_bills",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DueDate",
                table: "supplier_bills",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TermsCashDiscountPercent",
                table: "supplier_bills",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "supplier_cash_discounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierBillId = table.Column<Guid>(type: "uuid", nullable: false),
                    DiscountDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    WithinTerms = table.Column<bool>(type: "boolean", nullable: false),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PostedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReversedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_supplier_cash_discounts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_cash_discounts_TenantId_SupplierBillId",
                table: "supplier_cash_discounts",
                columns: new[] { "TenantId", "SupplierBillId" },
                unique: true,
                filter: "\"Status\" = 'Posted'");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_cash_discounts_TenantId_SupplierId",
                table: "supplier_cash_discounts",
                columns: new[] { "TenantId", "SupplierId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "supplier_cash_discounts");

            migrationBuilder.DropColumn(
                name: "CashDiscountDays",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "CashDiscountPercent",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "CreditDays",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "CashDiscountUntil",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "TermsCashDiscountPercent",
                table: "supplier_bills");
        }
    }
}

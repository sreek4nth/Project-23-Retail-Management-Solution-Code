using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_P0_6_ShiftAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_shifts_open_per_cashier",
                table: "shifts");

            migrationBuilder.AddColumn<Guid>(
                name: "ShiftId",
                table: "supplier_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StoreId",
                table: "shop_configurations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShiftId",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShiftId",
                table: "RefundTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShiftId",
                table: "customer_collections",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_supplier_payments_ShiftId",
                table: "supplier_payments",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_payments_TenantId_ShiftId",
                table: "supplier_payments",
                columns: new[] { "TenantId", "ShiftId" });

            migrationBuilder.CreateIndex(
                name: "uq_shifts_open_per_cashier",
                table: "shifts",
                columns: new[] { "TenantId", "CashierUserId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_sales_ShiftId",
                table: "sales",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_sales_TenantId_ShiftId",
                table: "sales",
                columns: new[] { "TenantId", "ShiftId" });

            migrationBuilder.CreateIndex(
                name: "IX_RefundTransactions_ShiftId",
                table: "RefundTransactions",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_RefundTransactions_TenantId_ShiftId",
                table: "RefundTransactions",
                columns: new[] { "TenantId", "ShiftId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_ShiftId",
                table: "customer_collections",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_TenantId_ShiftId",
                table: "customer_collections",
                columns: new[] { "TenantId", "ShiftId" });

            migrationBuilder.AddForeignKey(
                name: "fk_customer_collections_shift",
                table: "customer_collections",
                column: "ShiftId",
                principalTable: "shifts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_refund_transactions_shift",
                table: "RefundTransactions",
                column: "ShiftId",
                principalTable: "shifts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sales_shift",
                table: "sales",
                column: "ShiftId",
                principalTable: "shifts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_supplier_payments_shift",
                table: "supplier_payments",
                column: "ShiftId",
                principalTable: "shifts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_customer_collections_shift",
                table: "customer_collections");

            migrationBuilder.DropForeignKey(
                name: "fk_refund_transactions_shift",
                table: "RefundTransactions");

            migrationBuilder.DropForeignKey(
                name: "fk_sales_shift",
                table: "sales");

            migrationBuilder.DropForeignKey(
                name: "fk_supplier_payments_shift",
                table: "supplier_payments");

            migrationBuilder.DropIndex(
                name: "IX_supplier_payments_ShiftId",
                table: "supplier_payments");

            migrationBuilder.DropIndex(
                name: "IX_supplier_payments_TenantId_ShiftId",
                table: "supplier_payments");

            migrationBuilder.DropIndex(
                name: "uq_shifts_open_per_cashier",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "IX_sales_ShiftId",
                table: "sales");

            migrationBuilder.DropIndex(
                name: "IX_sales_TenantId_ShiftId",
                table: "sales");

            migrationBuilder.DropIndex(
                name: "IX_RefundTransactions_ShiftId",
                table: "RefundTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RefundTransactions_TenantId_ShiftId",
                table: "RefundTransactions");

            migrationBuilder.DropIndex(
                name: "IX_customer_collections_ShiftId",
                table: "customer_collections");

            migrationBuilder.DropIndex(
                name: "IX_customer_collections_TenantId_ShiftId",
                table: "customer_collections");

            migrationBuilder.DropColumn(
                name: "ShiftId",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "StoreId",
                table: "shop_configurations");

            migrationBuilder.DropColumn(
                name: "ShiftId",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "ShiftId",
                table: "RefundTransactions");

            migrationBuilder.DropColumn(
                name: "ShiftId",
                table: "customer_collections");

            migrationBuilder.CreateIndex(
                name: "uq_shifts_open_per_cashier",
                table: "shifts",
                columns: new[] { "TenantId", "StoreId", "CashierUserId" },
                unique: true,
                filter: "\"Status\" = 0");
        }
    }
}

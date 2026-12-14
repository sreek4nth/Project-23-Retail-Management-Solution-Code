using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_P0_ReturnRefundCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RefundTransactions_SaleReturnId",
                table: "RefundTransactions");

            migrationBuilder.AddColumn<decimal>(
                name: "CashierReturnApprovalLimit",
                table: "shop_configurations",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 1000.00m);

            migrationBuilder.AddColumn<Guid>(
                name: "ReturnApprovalTokenId",
                table: "SaleReturns",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturns_ReturnApprovalTokenId",
                table: "SaleReturns",
                column: "ReturnApprovalTokenId");

            migrationBuilder.CreateIndex(
                name: "IX_RefundTransactions_TenantId_SaleReturnId",
                table: "RefundTransactions",
                columns: new[] { "TenantId", "SaleReturnId" });

            migrationBuilder.CreateIndex(
                name: "ux_refund_transactions_legacy_one_per_return",
                table: "RefundTransactions",
                column: "SaleReturnId",
                unique: true,
                filter: "\"RefundReservationId\" IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_SaleReturns_approval_tokens_ReturnApprovalTokenId",
                table: "SaleReturns",
                column: "ReturnApprovalTokenId",
                principalTable: "approval_tokens",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SaleReturns_approval_tokens_ReturnApprovalTokenId",
                table: "SaleReturns");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturns_ReturnApprovalTokenId",
                table: "SaleReturns");

            migrationBuilder.DropIndex(
                name: "IX_RefundTransactions_TenantId_SaleReturnId",
                table: "RefundTransactions");

            migrationBuilder.DropIndex(
                name: "ux_refund_transactions_legacy_one_per_return",
                table: "RefundTransactions");

            migrationBuilder.DropColumn(
                name: "CashierReturnApprovalLimit",
                table: "shop_configurations");

            migrationBuilder.DropColumn(
                name: "ReturnApprovalTokenId",
                table: "SaleReturns");

            migrationBuilder.CreateIndex(
                name: "IX_RefundTransactions_SaleReturnId",
                table: "RefundTransactions",
                column: "SaleReturnId",
                unique: true);
        }
    }
}

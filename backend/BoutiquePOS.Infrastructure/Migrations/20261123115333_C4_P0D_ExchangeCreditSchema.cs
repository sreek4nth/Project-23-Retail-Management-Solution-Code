using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_P0D_ExchangeCreditSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ExchangeSaleReturnId",
                table: "payment_splits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ReplacementQuantity",
                table: "ExchangeTransactions",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeCreditApplied",
                table: "ExchangeTransactions",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReplacementSaleId",
                table: "ExchangeTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_splits_ExchangeSaleReturnId",
                table: "payment_splits",
                column: "ExchangeSaleReturnId");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeTransactions_ReplacementSaleId",
                table: "ExchangeTransactions",
                column: "ReplacementSaleId");

            migrationBuilder.AddForeignKey(
                name: "FK_ExchangeTransactions_sales_ReplacementSaleId",
                table: "ExchangeTransactions",
                column: "ReplacementSaleId",
                principalTable: "sales",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_payment_splits_SaleReturns_ExchangeSaleReturnId",
                table: "payment_splits",
                column: "ExchangeSaleReturnId",
                principalTable: "SaleReturns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExchangeTransactions_sales_ReplacementSaleId",
                table: "ExchangeTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_payment_splits_SaleReturns_ExchangeSaleReturnId",
                table: "payment_splits");

            migrationBuilder.DropIndex(
                name: "IX_payment_splits_ExchangeSaleReturnId",
                table: "payment_splits");

            migrationBuilder.DropIndex(
                name: "IX_ExchangeTransactions_ReplacementSaleId",
                table: "ExchangeTransactions");

            migrationBuilder.DropColumn(
                name: "ExchangeSaleReturnId",
                table: "payment_splits");

            migrationBuilder.DropColumn(
                name: "ExchangeCreditApplied",
                table: "ExchangeTransactions");

            migrationBuilder.DropColumn(
                name: "ReplacementSaleId",
                table: "ExchangeTransactions");

            migrationBuilder.AlterColumn<int>(
                name: "ReplacementQuantity",
                table: "ExchangeTransactions",
                type: "integer",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,3)",
                oldPrecision: 18,
                oldScale: 3);
        }
    }
}

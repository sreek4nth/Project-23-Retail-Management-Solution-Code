using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W2_ShopCounterOnTransactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CounterId",
                table: "shifts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "shifts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CounterId",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CounterId",
                table: "SaleReturns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "SaleReturns",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_shifts_counter",
                table: "shifts",
                column: "CounterId");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_ShopId",
                table: "shifts",
                column: "ShopId");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_tenant_shop_businessdate",
                table: "shifts",
                columns: new[] { "TenantId", "ShopId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_counter",
                table: "sales",
                column: "CounterId");

            migrationBuilder.CreateIndex(
                name: "IX_sales_ShopId",
                table: "sales",
                column: "ShopId");

            migrationBuilder.CreateIndex(
                name: "ix_sales_tenant_shop_created",
                table: "sales",
                columns: new[] { "TenantId", "ShopId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_sale_returns_counter",
                table: "SaleReturns",
                column: "CounterId");

            migrationBuilder.CreateIndex(
                name: "ix_sale_returns_tenant_shop_date",
                table: "SaleReturns",
                columns: new[] { "TenantId", "ShopId", "ReturnDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturns_ShopId",
                table: "SaleReturns",
                column: "ShopId");

            migrationBuilder.AddForeignKey(
                name: "fk_sale_returns_counter",
                table: "SaleReturns",
                column: "CounterId",
                principalTable: "counters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sale_returns_shop",
                table: "SaleReturns",
                column: "ShopId",
                principalTable: "shops",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sales_counter",
                table: "sales",
                column: "CounterId",
                principalTable: "counters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sales_shop",
                table: "sales",
                column: "ShopId",
                principalTable: "shops",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_shifts_counter",
                table: "shifts",
                column: "CounterId",
                principalTable: "counters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_shifts_shop",
                table: "shifts",
                column: "ShopId",
                principalTable: "shops",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_sale_returns_counter",
                table: "SaleReturns");

            migrationBuilder.DropForeignKey(
                name: "fk_sale_returns_shop",
                table: "SaleReturns");

            migrationBuilder.DropForeignKey(
                name: "fk_sales_counter",
                table: "sales");

            migrationBuilder.DropForeignKey(
                name: "fk_sales_shop",
                table: "sales");

            migrationBuilder.DropForeignKey(
                name: "fk_shifts_counter",
                table: "shifts");

            migrationBuilder.DropForeignKey(
                name: "fk_shifts_shop",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "ix_shifts_counter",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "IX_shifts_ShopId",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "ix_shifts_tenant_shop_businessdate",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "ix_sales_counter",
                table: "sales");

            migrationBuilder.DropIndex(
                name: "IX_sales_ShopId",
                table: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sales_tenant_shop_created",
                table: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sale_returns_counter",
                table: "SaleReturns");

            migrationBuilder.DropIndex(
                name: "ix_sale_returns_tenant_shop_date",
                table: "SaleReturns");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturns_ShopId",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "CounterId",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "CounterId",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "CounterId",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "SaleReturns");
        }
    }
}

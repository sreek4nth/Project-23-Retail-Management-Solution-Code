using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_CostingFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "GstAmountSnapshot",
                table: "SaleReturnItems",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "GstRateSnapshot",
                table: "SaleReturnItems",
                type: "numeric(5,2)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TaxInclusiveSnapshot",
                table: "SaleReturnItems",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TaxableAmountSnapshot",
                table: "SaleReturnItems",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCostSnapshot",
                table: "SaleReturnItems",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCostSnapshot",
                table: "sale_items",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AverageCost",
                table: "inventory_stocks",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalCostValue",
                table: "inventory_stocks",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CostDelta",
                table: "inventory_ledger",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "inventory_ledger",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "stock_cost_layers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    RemainingQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReferenceType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsEstimated = table.Column<bool>(type: "boolean", nullable: false),
                    EstimatedReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_cost_layers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_stock_cost_layers_ProductVariants_ProductVariantId",
                        column: x => x.ProductVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_stock_cost_layers_ProductVariantId",
                table: "stock_cost_layers",
                column: "ProductVariantId");

            migrationBuilder.CreateIndex(
                name: "IX_stock_cost_layers_TenantId_IsEstimated",
                table: "stock_cost_layers",
                columns: new[] { "TenantId", "IsEstimated" });

            migrationBuilder.CreateIndex(
                name: "IX_stock_cost_layers_TenantId_ProductVariantId_ReceivedAt",
                table: "stock_cost_layers",
                columns: new[] { "TenantId", "ProductVariantId", "ReceivedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stock_cost_layers");

            migrationBuilder.DropColumn(
                name: "GstAmountSnapshot",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "GstRateSnapshot",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "TaxInclusiveSnapshot",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "TaxableAmountSnapshot",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "UnitCostSnapshot",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "UnitCostSnapshot",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "AverageCost",
                table: "inventory_stocks");

            migrationBuilder.DropColumn(
                name: "TotalCostValue",
                table: "inventory_stocks");

            migrationBuilder.DropColumn(
                name: "CostDelta",
                table: "inventory_ledger");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "inventory_ledger");
        }
    }
}

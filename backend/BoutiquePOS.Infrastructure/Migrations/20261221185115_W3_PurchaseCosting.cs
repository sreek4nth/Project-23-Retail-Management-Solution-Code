using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W3_PurchaseCosting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AllocationRemainder",
                table: "supplier_bills",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BillDiscountAmount",
                table: "supplier_bills",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "CostingPolicy",
                table: "supplier_bills",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CostingStatus",
                table: "supplier_bills",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FreightAmount",
                table: "supplier_bills",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OtherChargesAmount",
                table: "supplier_bills",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "RoundingAmount",
                table: "supplier_bills",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "AllocatedBillDiscount",
                table: "supplier_bill_line_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AllocatedCharges",
                table: "supplier_bill_line_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AllocatedRemainder",
                table: "supplier_bill_line_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FreeQuantity",
                table: "supplier_bill_line_items",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "IncludedTax",
                table: "supplier_bill_line_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LandedUnitCost",
                table: "supplier_bill_line_items",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LandedValue",
                table: "supplier_bill_line_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LineDiscountAmount",
                table: "supplier_bill_line_items",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "FreeQuantity",
                table: "goods_receipt_line_items",
                type: "numeric(18,3)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllocationRemainder",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "BillDiscountAmount",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "CostingPolicy",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "CostingStatus",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "FreightAmount",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "OtherChargesAmount",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "RoundingAmount",
                table: "supplier_bills");

            migrationBuilder.DropColumn(
                name: "AllocatedBillDiscount",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "AllocatedCharges",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "AllocatedRemainder",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "FreeQuantity",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "IncludedTax",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "LandedUnitCost",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "LandedValue",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "LineDiscountAmount",
                table: "supplier_bill_line_items");

            migrationBuilder.DropColumn(
                name: "FreeQuantity",
                table: "goods_receipt_line_items");
        }
    }
}

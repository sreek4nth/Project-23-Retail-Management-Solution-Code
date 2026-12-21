using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W2_ReturnReceiptLineUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "EnteredQuantity",
                table: "SaleReturnItems",
                type: "numeric(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnteredUnitCode",
                table: "SaleReturnItems",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EnteredUnitFactor",
                table: "SaleReturnItems",
                type: "numeric(18,6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EnteredQuantity",
                table: "goods_receipt_line_items",
                type: "numeric(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnteredUnitCode",
                table: "goods_receipt_line_items",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EnteredUnitFactor",
                table: "goods_receipt_line_items",
                type: "numeric(18,6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EnteredQuantity",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "EnteredUnitCode",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "EnteredUnitFactor",
                table: "SaleReturnItems");

            migrationBuilder.DropColumn(
                name: "EnteredQuantity",
                table: "goods_receipt_line_items");

            migrationBuilder.DropColumn(
                name: "EnteredUnitCode",
                table: "goods_receipt_line_items");

            migrationBuilder.DropColumn(
                name: "EnteredUnitFactor",
                table: "goods_receipt_line_items");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W1_LineUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "EnteredQuantity",
                table: "stock_entries",
                type: "numeric(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnteredUnitCode",
                table: "stock_entries",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EnteredUnitFactor",
                table: "stock_entries",
                type: "numeric(18,6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EnteredQuantity",
                table: "purchase_order_line_items",
                type: "numeric(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnteredUnitCode",
                table: "purchase_order_line_items",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EnteredUnitFactor",
                table: "purchase_order_line_items",
                type: "numeric(18,6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EnteredQuantity",
                table: "stock_entries");

            migrationBuilder.DropColumn(
                name: "EnteredUnitCode",
                table: "stock_entries");

            migrationBuilder.DropColumn(
                name: "EnteredUnitFactor",
                table: "stock_entries");

            migrationBuilder.DropColumn(
                name: "EnteredQuantity",
                table: "purchase_order_line_items");

            migrationBuilder.DropColumn(
                name: "EnteredUnitCode",
                table: "purchase_order_line_items");

            migrationBuilder.DropColumn(
                name: "EnteredUnitFactor",
                table: "purchase_order_line_items");
        }
    }
}

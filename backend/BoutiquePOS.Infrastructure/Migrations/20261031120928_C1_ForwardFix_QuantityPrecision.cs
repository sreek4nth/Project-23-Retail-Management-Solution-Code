using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    public partial class C1_ForwardFix_QuantityPrecision : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(name: "QuantityDeducted", table: "sales_inventory_movements", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "ReturnQuantity", table: "SaleReturnItems", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "Quantity", table: "sale_items", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "ReturnQuantity", table: "ReturnLedger", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "OrderedQuantity", table: "purchase_order_line_items", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityOnHand", table: "inventory_stocks", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityChange", table: "inventory_ledger", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityBefore", table: "inventory_ledger", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityAfter", table: "inventory_ledger", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "ReceivedQuantity", table: "goods_receipt_line_items", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
            migrationBuilder.AlterColumn<decimal>(name: "Quantity", table: "external_order_items", type: "numeric(18,3)", nullable: false, oldClrType: typeof(decimal), oldType: "numeric");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(name: "QuantityDeducted", table: "sales_inventory_movements", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "ReturnQuantity", table: "SaleReturnItems", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "Quantity", table: "sale_items", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "ReturnQuantity", table: "ReturnLedger", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "OrderedQuantity", table: "purchase_order_line_items", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityOnHand", table: "inventory_stocks", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityChange", table: "inventory_ledger", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityBefore", table: "inventory_ledger", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "QuantityAfter", table: "inventory_ledger", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "ReceivedQuantity", table: "goods_receipt_line_items", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
            migrationBuilder.AlterColumn<decimal>(name: "Quantity", table: "external_order_items", type: "numeric", nullable: false, oldClrType: typeof(decimal), oldType: "numeric(18,3)");
        }
    }
}
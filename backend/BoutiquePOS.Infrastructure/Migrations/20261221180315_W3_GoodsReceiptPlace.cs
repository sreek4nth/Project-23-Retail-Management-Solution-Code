using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W3_GoodsReceiptPlace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ReceivingLocationId",
                table: "goods_receipts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceivingLocationKind",
                table: "goods_receipts",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReceivingShopId",
                table: "goods_receipts",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReceivingLocationId",
                table: "goods_receipts");

            migrationBuilder.DropColumn(
                name: "ReceivingLocationKind",
                table: "goods_receipts");

            migrationBuilder.DropColumn(
                name: "ReceivingShopId",
                table: "goods_receipts");
        }
    }
}

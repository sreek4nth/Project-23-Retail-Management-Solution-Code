using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C1_SaleSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ColorSnapshot",
                table: "sale_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HsnCodeSnapshot",
                table: "sale_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductCodeSnapshot",
                table: "sale_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductNameSnapshot",
                table: "sale_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SizeSnapshot",
                table: "sale_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SkuSnapshot",
                table: "sale_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerAddressSnapshot",
                table: "invoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerMobileSnapshot",
                table: "invoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerNameSnapshot",
                table: "invoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SnapshotCapturedAt",
                table: "invoices",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ColorSnapshot",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "HsnCodeSnapshot",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "ProductCodeSnapshot",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "ProductNameSnapshot",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "SizeSnapshot",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "SkuSnapshot",
                table: "sale_items");

            migrationBuilder.DropColumn(
                name: "CustomerAddressSnapshot",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "CustomerMobileSnapshot",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "CustomerNameSnapshot",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "SnapshotCapturedAt",
                table: "invoices");
        }
    }
}

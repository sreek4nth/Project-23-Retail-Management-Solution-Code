using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W5_3_PrintCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CopyNumber",
                table: "InvoicePrintLogs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CounterId",
                table: "InvoicePrintLogs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "InvoicePrintLogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShopId",
                table: "InvoicePrintLogs",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CopyNumber",
                table: "InvoicePrintLogs");

            migrationBuilder.DropColumn(
                name: "CounterId",
                table: "InvoicePrintLogs");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "InvoicePrintLogs");

            migrationBuilder.DropColumn(
                name: "ShopId",
                table: "InvoicePrintLogs");
        }
    }
}

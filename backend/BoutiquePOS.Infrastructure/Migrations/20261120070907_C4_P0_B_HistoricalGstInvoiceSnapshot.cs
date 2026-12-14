using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_P0_B_HistoricalGstInvoiceSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GstTypeSnapshot",
                table: "invoices",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegalBusinessNameSnapshot",
                table: "invoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupplierGstinSnapshot",
                table: "invoices",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GstTypeSnapshot",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "LegalBusinessNameSnapshot",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "SupplierGstinSnapshot",
                table: "invoices");
        }
    }
}

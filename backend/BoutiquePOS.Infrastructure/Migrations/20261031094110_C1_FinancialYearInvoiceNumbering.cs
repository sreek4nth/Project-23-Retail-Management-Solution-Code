using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C1_FinancialYearInvoiceNumbering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Rename the old table
            migrationBuilder.RenameTable(
                name: "invoice_sequences",
                newName: "invoice_series");

            // 2. Rename the index to match the new table name
            migrationBuilder.RenameIndex(
                name: "IX_invoice_sequences_TenantId",
                table: "invoice_series",
                newName: "IX_invoice_series_TenantId_StoreId_FinancialYear_SeriesCode");

            // 3. Add the new columns required for DEC-07
            migrationBuilder.AddColumn<Guid>(
                name: "StoreId",
                table: "invoice_series",
                type: "uuid",
                nullable: false,
                defaultValue: Guid.Empty);

            migrationBuilder.AddColumn<string>(
                name: "DeviceId",
                table: "invoice_series",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FinancialYear",
                table: "invoice_series",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "2025-26"); // Default to current FY for existing data

            migrationBuilder.AddColumn<string>(
                name: "SeriesCode",
                table: "invoice_series",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "INV");

            // 4. Drop the old index and create the new composite unique index
            migrationBuilder.DropIndex(
                name: "IX_invoice_series_TenantId_StoreId_FinancialYear_SeriesCode",
                table: "invoice_series");

            migrationBuilder.CreateIndex(
                name: "IX_invoice_series_TenantId_StoreId_FinancialYear_SeriesCode",
                table: "invoice_series",
                columns: new[] { "TenantId", "StoreId", "FinancialYear", "SeriesCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 1. Drop the new composite index
            migrationBuilder.DropIndex(
                name: "IX_invoice_series_TenantId_StoreId_FinancialYear_SeriesCode",
                table: "invoice_series");

            // 2. Remove the new columns
            migrationBuilder.DropColumn(
                name: "StoreId",
                table: "invoice_series");

            migrationBuilder.DropColumn(
                name: "DeviceId",
                table: "invoice_series");

            migrationBuilder.DropColumn(
                name: "FinancialYear",
                table: "invoice_series");

            migrationBuilder.DropColumn(
                name: "SeriesCode",
                table: "invoice_series");

            // 3. Recreate the old index
            migrationBuilder.CreateIndex(
                name: "IX_invoice_series_TenantId_StoreId_FinancialYear_SeriesCode",
                table: "invoice_series",
                column: "TenantId",
                unique: true);

            // 4. Rename the index back
            migrationBuilder.RenameIndex(
                name: "IX_invoice_series_TenantId_StoreId_FinancialYear_SeriesCode",
                table: "invoice_series",
                newName: "IX_invoice_sequences_TenantId");

            // 5. Rename the table back
            migrationBuilder.RenameTable(
                name: "invoice_series",
                newName: "invoice_sequences");
        }
    }
}
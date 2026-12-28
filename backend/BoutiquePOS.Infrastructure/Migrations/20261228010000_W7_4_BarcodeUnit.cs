using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <summary>
    /// W7-4 (GAP-W7-003): a barcode can name the unit it sells in (for example the BOX barcode of a pack of 12 PCS).
    /// Nullable: every existing barcode keeps selling in the item's base unit, as before.
    /// </summary>
    public partial class W7_4_BarcodeUnit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "UnitOfMeasureId",
                table: "product_variant_barcodes",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_product_variant_barcodes_unit",
                table: "product_variant_barcodes",
                column: "UnitOfMeasureId");

            migrationBuilder.AddForeignKey(
                name: "FK_product_variant_barcodes_units_of_measure_UnitOfMeasureId",
                table: "product_variant_barcodes",
                column: "UnitOfMeasureId",
                principalTable: "units_of_measure",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_product_variant_barcodes_units_of_measure_UnitOfMeasureId",
                table: "product_variant_barcodes");

            migrationBuilder.DropIndex(
                name: "ix_product_variant_barcodes_unit",
                table: "product_variant_barcodes");

            migrationBuilder.DropColumn(
                name: "UnitOfMeasureId",
                table: "product_variant_barcodes");
        }
    }
}

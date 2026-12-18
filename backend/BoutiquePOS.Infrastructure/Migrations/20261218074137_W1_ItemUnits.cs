using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W1_ItemUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "product_variant_units",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitOfMeasureId = table.Column<Guid>(type: "uuid", nullable: false),
                    Factor = table.Column<decimal>(type: "numeric(18,6)", nullable: false),
                    IsBase = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_variant_units", x => x.Id);
                    table.CheckConstraint("ck_product_variant_units_base_factor_one", "NOT \"IsBase\" OR \"Factor\" = 1");
                    table.CheckConstraint("ck_product_variant_units_factor_positive", "\"Factor\" > 0");
                    table.ForeignKey(
                        name: "FK_product_variant_units_ProductVariants_ProductVariantId",
                        column: x => x.ProductVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_product_variant_units_units_of_measure_UnitOfMeasureId",
                        column: x => x.UnitOfMeasureId,
                        principalTable: "units_of_measure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_product_variant_units_unit",
                table: "product_variant_units",
                column: "UnitOfMeasureId");

            migrationBuilder.CreateIndex(
                name: "uq_product_variant_units_one_base",
                table: "product_variant_units",
                column: "ProductVariantId",
                unique: true,
                filter: "\"IsBase\"");

            migrationBuilder.CreateIndex(
                name: "uq_product_variant_units_variant_unit",
                table: "product_variant_units",
                columns: new[] { "ProductVariantId", "UnitOfMeasureId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "product_variant_units");
        }
    }
}

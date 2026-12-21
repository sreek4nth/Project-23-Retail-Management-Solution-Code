using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W2_Estimates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "estimates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EstimateNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: true),
                    OriginEstimateId = table.Column<Guid>(type: "uuid", nullable: true),
                    OriginEstimateNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CustomerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CustomerPhone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TaxableTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    GstTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    GrandTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_estimates", x => x.Id);
                    table.ForeignKey(
                        name: "fk_estimates_origin",
                        column: x => x.OriginEstimateId,
                        principalTable: "estimates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_estimates_shop",
                        column: x => x.ShopId,
                        principalTable: "shops",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "estimate_lines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EstimateId = table.Column<Guid>(type: "uuid", nullable: false),
                    LineNumber = table.Column<int>(type: "integer", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductNameSnapshot = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    SkuSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    HsnCodeSnapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    RateSlot = table.Column<int>(type: "integer", nullable: true),
                    RateName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    EnteredUnitCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    EnteredUnitFactor = table.Column<decimal>(type: "numeric(18,6)", nullable: true),
                    EnteredQuantity = table.Column<decimal>(type: "numeric(18,3)", nullable: true),
                    EnteredUnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    GstRate = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    TaxInclusive = table.Column<bool>(type: "boolean", nullable: false),
                    LineSubtotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TaxableAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    GstAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    LineTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ConvertedSaleId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConvertedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_estimate_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_estimate_lines_estimates_EstimateId",
                        column: x => x.EstimateId,
                        principalTable: "estimates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_estimate_lines_sale",
                        column: x => x.ConvertedSaleId,
                        principalTable: "sales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_estimate_lines_variant",
                        column: x => x.ProductVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_estimate_lines_converted_sale",
                table: "estimate_lines",
                column: "ConvertedSaleId");

            migrationBuilder.CreateIndex(
                name: "IX_estimate_lines_ProductVariantId",
                table: "estimate_lines",
                column: "ProductVariantId");

            migrationBuilder.CreateIndex(
                name: "ux_estimate_lines_estimate_line",
                table: "estimate_lines",
                columns: new[] { "EstimateId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_estimates_origin",
                table: "estimates",
                column: "OriginEstimateId");

            migrationBuilder.CreateIndex(
                name: "IX_estimates_ShopId",
                table: "estimates",
                column: "ShopId");

            migrationBuilder.CreateIndex(
                name: "ix_estimates_tenant_created",
                table: "estimates",
                columns: new[] { "TenantId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ux_estimates_tenant_number",
                table: "estimates",
                columns: new[] { "TenantId", "EstimateNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "estimate_lines");

            migrationBuilder.DropTable(
                name: "estimates");
        }
    }
}

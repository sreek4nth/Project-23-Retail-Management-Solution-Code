using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W1_Rates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "variant_rate_changes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Slot = table.Column<int>(type: "integer", nullable: false),
                    OldPrice = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    NewPrice = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    ChangedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variant_rate_changes", x => x.Id);
                    table.CheckConstraint("ck_variant_rate_changes_slot", "\"Slot\" BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_variant_rate_changes_ProductVariants_ProductVariantId",
                        column: x => x.ProductVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "variant_rates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Slot = table.Column<int>(type: "integer", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variant_rates", x => x.Id);
                    table.CheckConstraint("ck_variant_rates_price", "\"Price\" >= 0");
                    table.CheckConstraint("ck_variant_rates_slot", "\"Slot\" BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_variant_rates_ProductVariants_ProductVariantId",
                        column: x => x.ProductVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_variant_rate_changes_variant_time",
                table: "variant_rate_changes",
                columns: new[] { "ProductVariantId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "uq_variant_rates_variant_slot",
                table: "variant_rates",
                columns: new[] { "ProductVariantId", "Slot" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "variant_rate_changes");

            migrationBuilder.DropTable(
                name: "variant_rates");
        }
    }
}

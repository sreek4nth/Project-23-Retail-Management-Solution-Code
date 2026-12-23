using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W5_1_Commission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "commission_rules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Basis = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RatePercent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SetByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commission_rules", x => x.Id);
                    table.CheckConstraint("ck_commission_rules_rate", "\"RatePercent\" >= 0 AND \"RatePercent\" <= 50");
                });

            migrationBuilder.CreateTable(
                name: "painters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Mobile = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_painters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "commission_entries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PainterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SaleId = table.Column<Guid>(type: "uuid", nullable: true),
                    SaleReturnId = table.Column<Guid>(type: "uuid", nullable: true),
                    PayoutId = table.Column<Guid>(type: "uuid", nullable: true),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: true),
                    RuleVersion = table.Column<int>(type: "integer", nullable: true),
                    BaseAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: true),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commission_entries", x => x.Id);
                    table.ForeignKey(
                        name: "fk_commission_entries_painter",
                        column: x => x.PainterId,
                        principalTable: "painters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "commission_payouts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PainterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PaymentMode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ShiftId = table.Column<Guid>(type: "uuid", nullable: true),
                    CashMovementId = table.Column<Guid>(type: "uuid", nullable: true),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: true),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaidByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaidAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commission_payouts", x => x.Id);
                    table.CheckConstraint("ck_commission_payouts_amount_positive", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "fk_commission_payouts_painter",
                        column: x => x.PainterId,
                        principalTable: "painters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "painter_sale_links",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SaleId = table.Column<Guid>(type: "uuid", nullable: false),
                    PainterId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: true),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    LinkedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LinkedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_painter_sale_links", x => x.Id);
                    table.ForeignKey(
                        name: "fk_painter_sale_links_painter",
                        column: x => x.PainterId,
                        principalTable: "painters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_painter_sale_links_sale",
                        column: x => x.SaleId,
                        principalTable: "sales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_commission_entries_PainterId",
                table: "commission_entries",
                column: "PainterId");

            migrationBuilder.CreateIndex(
                name: "IX_commission_entries_TenantId_PainterId_OccurredAt",
                table: "commission_entries",
                columns: new[] { "TenantId", "PainterId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "ux_commission_entries_payout",
                table: "commission_entries",
                columns: new[] { "TenantId", "PayoutId" },
                unique: true,
                filter: "\"Kind\" = 'Payout'");

            migrationBuilder.CreateIndex(
                name: "ux_commission_entries_return",
                table: "commission_entries",
                columns: new[] { "TenantId", "SaleReturnId" },
                unique: true,
                filter: "\"Kind\" = 'ReturnAdjustment'");

            migrationBuilder.CreateIndex(
                name: "ux_commission_entries_void",
                table: "commission_entries",
                columns: new[] { "TenantId", "SaleId" },
                unique: true,
                filter: "\"Kind\" = 'VoidAdjustment'");

            migrationBuilder.CreateIndex(
                name: "IX_commission_payouts_CashMovementId",
                table: "commission_payouts",
                column: "CashMovementId",
                unique: true,
                filter: "\"CashMovementId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_commission_payouts_PainterId",
                table: "commission_payouts",
                column: "PainterId");

            migrationBuilder.CreateIndex(
                name: "IX_commission_payouts_TenantId_PainterId_PaidAt",
                table: "commission_payouts",
                columns: new[] { "TenantId", "PainterId", "PaidAt" });

            migrationBuilder.CreateIndex(
                name: "IX_commission_rules_TenantId_Version",
                table: "commission_rules",
                columns: new[] { "TenantId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_painter_sale_links_PainterId",
                table: "painter_sale_links",
                column: "PainterId");

            migrationBuilder.CreateIndex(
                name: "IX_painter_sale_links_SaleId",
                table: "painter_sale_links",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_painter_sale_links_TenantId_PainterId",
                table: "painter_sale_links",
                columns: new[] { "TenantId", "PainterId" });

            migrationBuilder.CreateIndex(
                name: "IX_painter_sale_links_TenantId_SaleId",
                table: "painter_sale_links",
                columns: new[] { "TenantId", "SaleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_painters_TenantId_Mobile",
                table: "painters",
                columns: new[] { "TenantId", "Mobile" },
                unique: true,
                filter: "\"Mobile\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_painters_TenantId_Name",
                table: "painters",
                columns: new[] { "TenantId", "Name" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "commission_entries");

            migrationBuilder.DropTable(
                name: "commission_payouts");

            migrationBuilder.DropTable(
                name: "commission_rules");

            migrationBuilder.DropTable(
                name: "painter_sale_links");

            migrationBuilder.DropTable(
                name: "painters");
        }
    }
}

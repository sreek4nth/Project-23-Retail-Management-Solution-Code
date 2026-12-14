using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_P0_5_SaleVoid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "VoidedAt",
                table: "sales",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "sale_voids",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SaleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    VoidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    VoidedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovalTokenId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShiftId = table.Column<Guid>(type: "uuid", nullable: true),
                    GrandTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CashReturned = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    NonCashReturned = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CreditReversed = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    StoreCreditReissued = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sale_voids", x => x.Id);
                    table.ForeignKey(
                        name: "fk_sale_voids_approval_token",
                        column: x => x.ApprovalTokenId,
                        principalTable: "approval_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sale_voids_sale",
                        column: x => x.SaleId,
                        principalTable: "sales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sale_voids_shift",
                        column: x => x.ShiftId,
                        principalTable: "shifts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sale_voids_ApprovalTokenId",
                table: "sale_voids",
                column: "ApprovalTokenId");

            migrationBuilder.CreateIndex(
                name: "IX_sale_voids_ShiftId",
                table: "sale_voids",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_sale_voids_TenantId_ShiftId",
                table: "sale_voids",
                columns: new[] { "TenantId", "ShiftId" });

            migrationBuilder.CreateIndex(
                name: "IX_sale_voids_TenantId_VoidedAt",
                table: "sale_voids",
                columns: new[] { "TenantId", "VoidedAt" });

            migrationBuilder.CreateIndex(
                name: "ux_sale_voids_sale",
                table: "sale_voids",
                column: "SaleId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sale_voids");

            migrationBuilder.DropColumn(
                name: "VoidedAt",
                table: "sales");
        }
    }
}

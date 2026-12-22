using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W4_CashierClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DenominationsJson",
                table: "shift_closes",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "tender_checks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: true),
                    PaymentMode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SettlementReference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CheckedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SupersedesCheckId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_checks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tender_checks_TenantId_SettlementReference",
                table: "tender_checks",
                columns: new[] { "TenantId", "SettlementReference" });

            migrationBuilder.CreateIndex(
                name: "IX_tender_checks_TenantId_ShopId_CheckedAt",
                table: "tender_checks",
                columns: new[] { "TenantId", "ShopId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "ux_tender_checks_current",
                table: "tender_checks",
                columns: new[] { "TenantId", "SourceType", "SourceId" },
                unique: true,
                filter: "\"IsCurrent\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tender_checks");

            migrationBuilder.DropColumn(
                name: "DenominationsJson",
                table: "shift_closes");
        }
    }
}

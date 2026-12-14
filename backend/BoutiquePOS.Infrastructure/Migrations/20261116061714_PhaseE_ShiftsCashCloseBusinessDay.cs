using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PhaseE_ShiftsCashCloseBusinessDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "shifts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StoreId = table.Column<Guid>(type: "uuid", nullable: false),
                    CashierUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OpeningFloat = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CurrentCloseId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReopenedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReopenedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReopenReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReopenApprovalTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shifts", x => x.Id);
                    table.ForeignKey(
                        name: "fk_shifts_cashier_user",
                        column: x => x.CashierUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shifts_closed_by_user",
                        column: x => x.ClosedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shifts_opened_by_user",
                        column: x => x.OpenedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shifts_reopen_approval_token",
                        column: x => x.ReopenApprovalTokenId,
                        principalTable: "approval_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shifts_reopened_by_user",
                        column: x => x.ReopenedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shop_configurations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessDayCutoffLocal = table.Column<TimeSpan>(type: "time", nullable: false, defaultValue: new TimeSpan(0, 4, 0, 0, 0)),
                    TimezoneId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "Asia/Kolkata"),
                    CashierCashVarianceLimit = table.Column<decimal>(type: "numeric(18,2)", nullable: false, defaultValue: 100.00m),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shop_configurations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "cash_movements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShiftId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ReasonDetail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cash_movements", x => x.Id);
                    table.CheckConstraint("ck_cash_movements_amount_positive", "\"Amount\" > 0");
                    table.CheckConstraint("ck_cash_movements_other_reason", "\"Reason\" <> 5 OR (\"ReasonDetail\" IS NOT NULL AND LENGTH(\"ReasonDetail\") > 0)");
                    table.ForeignKey(
                        name: "fk_cash_movements_recorded_by_user",
                        column: x => x.RecordedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cash_movements_shift",
                        column: x => x.ShiftId,
                        principalTable: "shifts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shift_closes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShiftId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    ExpectedCash = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CountedCash = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Variance = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    VarianceReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    VarianceApprovalTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                    BusinessDatesTouched = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ClosedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupersedesCloseId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shift_closes", x => x.Id);
                    table.CheckConstraint("ck_shift_closes_variance", "\"Variance\" = \"CountedCash\" - \"ExpectedCash\"");
                    table.ForeignKey(
                        name: "fk_shift_closes_closed_by_user",
                        column: x => x.ClosedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_closes_shift",
                        column: x => x.ShiftId,
                        principalTable: "shifts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_closes_supersedes",
                        column: x => x.SupersedesCloseId,
                        principalTable: "shift_closes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_closes_variance_approval_token",
                        column: x => x.VarianceApprovalTokenId,
                        principalTable: "approval_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_cash_movements_RecordedByUserId",
                table: "cash_movements",
                column: "RecordedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_cash_movements_ShiftId",
                table: "cash_movements",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_tenant_businessdate",
                table: "cash_movements",
                columns: new[] { "TenantId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_tenant_shift_occurred",
                table: "cash_movements",
                columns: new[] { "TenantId", "ShiftId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_closes_ClosedByUserId",
                table: "shift_closes",
                column: "ClosedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_shift_closes_SupersedesCloseId",
                table: "shift_closes",
                column: "SupersedesCloseId");

            migrationBuilder.CreateIndex(
                name: "ix_shift_closes_tenant_closedat",
                table: "shift_closes",
                columns: new[] { "TenantId", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_shift_closes_VarianceApprovalTokenId",
                table: "shift_closes",
                column: "VarianceApprovalTokenId");

            migrationBuilder.CreateIndex(
                name: "uq_shift_closes_shift_version",
                table: "shift_closes",
                columns: new[] { "ShiftId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shifts_CashierUserId",
                table: "shifts",
                column: "CashierUserId");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_ClosedByUserId",
                table: "shifts",
                column: "ClosedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_OpenedByUserId",
                table: "shifts",
                column: "OpenedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_ReopenApprovalTokenId",
                table: "shifts",
                column: "ReopenApprovalTokenId");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_ReopenedByUserId",
                table: "shifts",
                column: "ReopenedByUserId");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_tenant_businessdate_store",
                table: "shifts",
                columns: new[] { "TenantId", "BusinessDate", "StoreId" });

            migrationBuilder.CreateIndex(
                name: "uq_shifts_open_per_cashier",
                table: "shifts",
                columns: new[] { "TenantId", "StoreId", "CashierUserId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "uq_shop_configurations_tenant",
                table: "shop_configurations",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cash_movements");

            migrationBuilder.DropTable(
                name: "shift_closes");

            migrationBuilder.DropTable(
                name: "shop_configurations");

            migrationBuilder.DropTable(
                name: "shifts");
        }
    }
}

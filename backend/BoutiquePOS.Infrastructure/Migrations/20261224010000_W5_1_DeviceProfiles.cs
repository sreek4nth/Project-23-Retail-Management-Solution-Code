using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W5_1_DeviceProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "device_profiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Alias = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Connection = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    DriverNotes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    BrowserOs = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: true),
                    CounterId = table.Column<Guid>(type: "uuid", nullable: true),
                    ScannerPrefix = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    ScannerSuffix = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    ScannerTerminator = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    DuplicateWindowMs = table.Column<int>(type: "integer", nullable: false),
                    PaperLayout = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastTestAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastTestOutcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    LastTestNote = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    LastTestByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_profiles", x => x.Id);
                    table.CheckConstraint("ck_device_profiles_kind", "\"Kind\" IN ('Scanner', 'Printer')");
                    table.CheckConstraint("ck_device_profiles_terminator", "\"ScannerTerminator\" IS NULL OR \"ScannerTerminator\" IN ('Enter', 'Tab')");
                    table.CheckConstraint("ck_device_profiles_test", "\"LastTestOutcome\" IS NULL OR \"LastTestOutcome\" IN ('Passed', 'Failed')");
                    table.CheckConstraint("ck_device_profiles_window", "\"DuplicateWindowMs\" BETWEEN 0 AND 1000");
                });

            migrationBuilder.CreateIndex(
                name: "IX_device_profiles_TenantId_Kind_ShopId_CounterId",
                table: "device_profiles",
                columns: new[] { "TenantId", "Kind", "ShopId", "CounterId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "device_profiles");
        }
    }
}

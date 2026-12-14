using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_ApprovalTokenSupersede : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_approval_tokens_ReferenceEntityType_ReferenceEntityId",
                table: "approval_tokens");

            migrationBuilder.AddColumn<DateTime>(
                name: "SupersededAt",
                table: "approval_tokens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_approval_tokens_ReferenceEntityType_ReferenceEntityId",
                table: "approval_tokens",
                columns: new[] { "ReferenceEntityType", "ReferenceEntityId" },
                unique: true,
                filter: "\"ReferenceEntityId\" IS NOT NULL AND \"ConsumedAt\" IS NULL AND \"SupersededAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_approval_tokens_ReferenceEntityType_ReferenceEntityId",
                table: "approval_tokens");

            migrationBuilder.DropColumn(
                name: "SupersededAt",
                table: "approval_tokens");

            migrationBuilder.CreateIndex(
                name: "IX_approval_tokens_ReferenceEntityType_ReferenceEntityId",
                table: "approval_tokens",
                columns: new[] { "ReferenceEntityType", "ReferenceEntityId" },
                unique: true,
                filter: "\"ReferenceEntityId\" IS NOT NULL AND \"ConsumedAt\" IS NULL");
        }
    }
}

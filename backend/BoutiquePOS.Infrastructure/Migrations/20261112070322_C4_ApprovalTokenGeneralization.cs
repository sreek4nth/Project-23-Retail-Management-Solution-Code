using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    public partial class C4_ApprovalTokenGeneralization : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(name: "manager_approval_tokens", newName: "approval_tokens");
            migrationBuilder.DropIndex(name: "IX_manager_approval_tokens_SaleId", table: "approval_tokens");
            migrationBuilder.RenameIndex(name: "IX_manager_approval_tokens_TenantId_CashierUserId_ConsumedAt", table: "approval_tokens", newName: "IX_approval_tokens_TenantId_CashierUserId_ConsumedAt");
            migrationBuilder.AddColumn<string>(name: "Purpose", table: "approval_tokens", type: "character varying(50)", maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ReferenceEntityType", table: "approval_tokens", type: "character varying(50)", maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<Guid>(name: "ReferenceEntityId", table: "approval_tokens", type: "uuid", nullable: true);
            migrationBuilder.Sql("UPDATE approval_tokens SET \"Purpose\" = 'SaleDiscount' WHERE \"Purpose\" IS NULL;");
            migrationBuilder.Sql("UPDATE approval_tokens SET \"ReferenceEntityType\" = 'Sale', \"ReferenceEntityId\" = \"SaleId\" WHERE \"SaleId\" IS NOT NULL;");
            migrationBuilder.AlterColumn<string>(name: "Purpose", table: "approval_tokens", type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "SaleDiscount", oldClrType: typeof(string), oldType: "character varying(50)", oldMaxLength: 50, oldNullable: true);
            migrationBuilder.DropColumn(name: "SaleId", table: "approval_tokens");
            migrationBuilder.CreateIndex(name: "IX_approval_tokens_ReferenceEntityType_ReferenceEntityId", table: "approval_tokens", columns: new[] { "ReferenceEntityType", "ReferenceEntityId" }, unique: true, filter: "\"ReferenceEntityId\" IS NOT NULL AND \"ConsumedAt\" IS NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_approval_tokens_ReferenceEntityType_ReferenceEntityId", table: "approval_tokens");
            migrationBuilder.AddColumn<Guid>(name: "SaleId", table: "approval_tokens", type: "uuid", nullable: true);
            migrationBuilder.Sql("UPDATE approval_tokens SET \"SaleId\" = \"ReferenceEntityId\" WHERE \"ReferenceEntityType\" = 'Sale' AND \"ReferenceEntityId\" IS NOT NULL;");
            migrationBuilder.DropColumn(name: "Purpose", table: "approval_tokens");
            migrationBuilder.DropColumn(name: "ReferenceEntityType", table: "approval_tokens");
            migrationBuilder.DropColumn(name: "ReferenceEntityId", table: "approval_tokens");
            migrationBuilder.RenameIndex(name: "IX_approval_tokens_TenantId_CashierUserId_ConsumedAt", table: "approval_tokens", newName: "IX_manager_approval_tokens_TenantId_CashierUserId_ConsumedAt");
            migrationBuilder.CreateIndex(name: "IX_manager_approval_tokens_SaleId", table: "approval_tokens", column: "SaleId", unique: true, filter: "\"SaleId\" IS NOT NULL");
            migrationBuilder.RenameTable(name: "approval_tokens", newName: "manager_approval_tokens");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W3_DocumentTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExtractedText",
                table: "supplier_documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TemplateId",
                table: "supplier_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TemplateVersion",
                table: "supplier_documents",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "supplier_document_templates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    RulesJson = table.Column<string>(type: "text", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_supplier_document_templates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "supplier_item_aliases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierItemText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_supplier_item_aliases", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_document_templates_TenantId_FamilyId",
                table: "supplier_document_templates",
                columns: new[] { "TenantId", "FamilyId" },
                unique: true,
                filter: "\"IsCurrent\"");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_document_templates_TenantId_FamilyId_Version",
                table: "supplier_document_templates",
                columns: new[] { "TenantId", "FamilyId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_supplier_document_templates_TenantId_SupplierId",
                table: "supplier_document_templates",
                columns: new[] { "TenantId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_item_aliases_TenantId_SupplierId_SupplierItemText",
                table: "supplier_item_aliases",
                columns: new[] { "TenantId", "SupplierId", "SupplierItemText" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "supplier_document_templates");

            migrationBuilder.DropTable(
                name: "supplier_item_aliases");

            migrationBuilder.DropColumn(
                name: "ExtractedText",
                table: "supplier_documents");

            migrationBuilder.DropColumn(
                name: "TemplateId",
                table: "supplier_documents");

            migrationBuilder.DropColumn(
                name: "TemplateVersion",
                table: "supplier_documents");
        }
    }
}

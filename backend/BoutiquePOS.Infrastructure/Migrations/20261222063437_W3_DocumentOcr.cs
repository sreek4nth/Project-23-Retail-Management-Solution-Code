using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W3_DocumentOcr : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LowConfidenceWords",
                table: "supplier_documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TextSource",
                table: "supplier_documents",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LowConfidenceWords",
                table: "supplier_documents");

            migrationBuilder.DropColumn(
                name: "TextSource",
                table: "supplier_documents");
        }
    }
}

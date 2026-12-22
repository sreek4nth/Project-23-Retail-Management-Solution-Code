using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W4_CrossShopReturn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DeliveryTaskId",
                table: "SaleReturns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReturnLocationId",
                table: "SaleReturns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReturnLocationKind",
                table: "SaleReturns",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturns_TenantId_DeliveryTaskId",
                table: "SaleReturns",
                columns: new[] { "TenantId", "DeliveryTaskId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SaleReturns_TenantId_DeliveryTaskId",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "DeliveryTaskId",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "ReturnLocationId",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "ReturnLocationKind",
                table: "SaleReturns");
        }
    }
}

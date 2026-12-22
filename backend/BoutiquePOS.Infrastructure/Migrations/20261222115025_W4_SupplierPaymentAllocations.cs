using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W4_SupplierPaymentAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReversalReason",
                table: "supplier_payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReversedAt",
                table: "supplier_payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReversedByUserId",
                table: "supplier_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "supplier_payment_allocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierPaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierBillId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ReversedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_supplier_payment_allocations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_supplier_payment_allocations_supplier_bills_SupplierBillId",
                        column: x => x.SupplierBillId,
                        principalTable: "supplier_bills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_supplier_payment_allocations_supplier_payments_SupplierPaym~",
                        column: x => x.SupplierPaymentId,
                        principalTable: "supplier_payments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_payment_allocations_SupplierBillId",
                table: "supplier_payment_allocations",
                column: "SupplierBillId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_payment_allocations_SupplierPaymentId",
                table: "supplier_payment_allocations",
                column: "SupplierPaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_supplier_payment_allocations_TenantId_SupplierBillId",
                table: "supplier_payment_allocations",
                columns: new[] { "TenantId", "SupplierBillId" });

            migrationBuilder.CreateIndex(
                name: "IX_supplier_payment_allocations_TenantId_SupplierPaymentId",
                table: "supplier_payment_allocations",
                columns: new[] { "TenantId", "SupplierPaymentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "supplier_payment_allocations");

            migrationBuilder.DropColumn(
                name: "ReversalReason",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "ReversedAt",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "ReversedByUserId",
                table: "supplier_payments");
        }
    }
}

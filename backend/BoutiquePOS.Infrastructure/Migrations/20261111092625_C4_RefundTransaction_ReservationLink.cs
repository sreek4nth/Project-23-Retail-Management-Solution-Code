using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C4_RefundTransaction_ReservationLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RefundReservationId",
                table: "RefundTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefundTransactions_RefundReservationId",
                table: "RefundTransactions",
                column: "RefundReservationId",
                unique: true,
                filter: "\"RefundReservationId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_RefundTransactions_RefundReservations_RefundReservationId",
                table: "RefundTransactions",
                column: "RefundReservationId",
                principalTable: "RefundReservations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RefundTransactions_RefundReservations_RefundReservationId",
                table: "RefundTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RefundTransactions_RefundReservationId",
                table: "RefundTransactions");

            migrationBuilder.DropColumn(
                name: "RefundReservationId",
                table: "RefundTransactions");
        }
    }
}

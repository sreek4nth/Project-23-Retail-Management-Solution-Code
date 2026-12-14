using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class C3_TenderFieldsOnPaymentSplit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CashApplied",
                table: "payment_splits",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CashReceived",
                table: "payment_splits",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ChangeGiven",
                table: "payment_splits",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsManual",
                table: "payment_splits",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "Operator",
                table: "payment_splits",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CashApplied",
                table: "payment_splits");

            migrationBuilder.DropColumn(
                name: "CashReceived",
                table: "payment_splits");

            migrationBuilder.DropColumn(
                name: "ChangeGiven",
                table: "payment_splits");

            migrationBuilder.DropColumn(
                name: "IsManual",
                table: "payment_splits");

            migrationBuilder.DropColumn(
                name: "Operator",
                table: "payment_splits");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PhaseD_CustomerCreditStoreCreditCollections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreditApprovalId",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "credit_limit_approvals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ApprovedAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    State = table.Column<int>(type: "integer", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RejectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ApprovalTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credit_limit_approvals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_credit_limit_approvals_approval_tokens_ApprovalTokenId",
                        column: x => x.ApprovalTokenId,
                        principalTable: "approval_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credit_limit_approvals_customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_collections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    AppliedAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    UnappliedAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PaymentMode = table.Column<int>(type: "integer", nullable: false),
                    ReferenceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CollectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CollectedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReversedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversalApprovalTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_collections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_customer_collections_approval_tokens_ReversalApprovalTokenId",
                        column: x => x.ReversalApprovalTokenId,
                        principalTable: "approval_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_collections_customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_ledgers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    AmountDelta = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    BalanceAfter = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ReferenceType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    PostedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_ledgers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_customer_ledgers_customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "store_credit_accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CurrentBalance = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    RowVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_store_credit_accounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_store_credit_accounts_customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "store_credit_ledgers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountDelta = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    BalanceAfter = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ReferenceType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    PostedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_store_credit_ledgers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_store_credit_ledgers_customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_collection_allocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerCollectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerLedgerId = table.Column<Guid>(type: "uuid", nullable: false),
                    AppliedAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ReversedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_collection_allocations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_customer_collection_allocations_customer_collections_Custom~",
                        column: x => x.CustomerCollectionId,
                        principalTable: "customer_collections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_customer_collection_allocations_customer_ledgers_CustomerLe~",
                        column: x => x.CustomerLedgerId,
                        principalTable: "customer_ledgers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sales_CreditApprovalId",
                table: "sales",
                column: "CreditApprovalId");

            migrationBuilder.CreateIndex(
                name: "IX_credit_limit_approvals_ApprovalTokenId",
                table: "credit_limit_approvals",
                column: "ApprovalTokenId");

            migrationBuilder.CreateIndex(
                name: "IX_credit_limit_approvals_CustomerId",
                table: "credit_limit_approvals",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_credit_limit_approvals_TenantId_CustomerId_State",
                table: "credit_limit_approvals",
                columns: new[] { "TenantId", "CustomerId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_credit_limit_approvals_TenantId_State_ExpiresAt",
                table: "credit_limit_approvals",
                columns: new[] { "TenantId", "State", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_collection_allocations_CustomerCollectionId",
                table: "customer_collection_allocations",
                column: "CustomerCollectionId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_collection_allocations_CustomerLedgerId",
                table: "customer_collection_allocations",
                column: "CustomerLedgerId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_collection_allocations_TenantId_CustomerCollection~",
                table: "customer_collection_allocations",
                columns: new[] { "TenantId", "CustomerCollectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_collection_allocations_TenantId_CustomerLedgerId",
                table: "customer_collection_allocations",
                columns: new[] { "TenantId", "CustomerLedgerId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_CustomerId",
                table: "customer_collections",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_ReversalApprovalTokenId",
                table: "customer_collections",
                column: "ReversalApprovalTokenId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_TenantId_CustomerId_CollectedAt",
                table: "customer_collections",
                columns: new[] { "TenantId", "CustomerId", "CollectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_TenantId_IdempotencyKey",
                table: "customer_collections",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_customer_collections_TenantId_ReversedAt",
                table: "customer_collections",
                columns: new[] { "TenantId", "ReversedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_ledgers_CustomerId",
                table: "customer_ledgers",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_ledgers_ReferenceType_ReferenceId",
                table: "customer_ledgers",
                columns: new[] { "ReferenceType", "ReferenceId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_ledgers_TenantId_CustomerId_PostedAt",
                table: "customer_ledgers",
                columns: new[] { "TenantId", "CustomerId", "PostedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_store_credit_accounts_CustomerId",
                table: "store_credit_accounts",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_store_credit_accounts_TenantId_CustomerId",
                table: "store_credit_accounts",
                columns: new[] { "TenantId", "CustomerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_store_credit_ledgers_CustomerId",
                table: "store_credit_ledgers",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_store_credit_ledgers_ReferenceType_ReferenceId",
                table: "store_credit_ledgers",
                columns: new[] { "ReferenceType", "ReferenceId" });

            migrationBuilder.CreateIndex(
                name: "IX_store_credit_ledgers_TenantId_CustomerId_PostedAt",
                table: "store_credit_ledgers",
                columns: new[] { "TenantId", "CustomerId", "PostedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_sales_approval_tokens_CreditApprovalId",
                table: "sales",
                column: "CreditApprovalId",
                principalTable: "approval_tokens",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_sales_approval_tokens_CreditApprovalId",
                table: "sales");

            migrationBuilder.DropTable(
                name: "credit_limit_approvals");

            migrationBuilder.DropTable(
                name: "customer_collection_allocations");

            migrationBuilder.DropTable(
                name: "store_credit_accounts");

            migrationBuilder.DropTable(
                name: "store_credit_ledgers");

            migrationBuilder.DropTable(
                name: "customer_collections");

            migrationBuilder.DropTable(
                name: "customer_ledgers");

            migrationBuilder.DropIndex(
                name: "IX_sales_CreditApprovalId",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "CreditApprovalId",
                table: "sales");
        }
    }
}

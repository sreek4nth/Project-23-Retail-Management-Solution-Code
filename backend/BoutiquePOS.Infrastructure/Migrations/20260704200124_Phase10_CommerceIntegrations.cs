using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase10_CommerceIntegrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "integration_providers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LastTestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastTestSucceeded = table.Column<bool>(type: "boolean", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_providers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "notification_queue",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TriggerType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    RecipientPhone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TemplatePayload = table.Column<string>(type: "jsonb", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LastAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_queue", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "external_orders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IntegrationProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalOrderId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExternalOrderNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OrderedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CustomerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CustomerPhone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    TotalAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ImportStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PaymentReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RawPayloadSnapshot = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_orders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_external_orders_integration_providers_IntegrationProviderId",
                        column: x => x.IntegrationProviderId,
                        principalTable: "integration_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "external_product_mappings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IntegrationProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalProductId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExternalVariantId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExternalSku = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LastSyncedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SyncStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_product_mappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_external_product_mappings_integration_providers_Integration~",
                        column: x => x.IntegrationProviderId,
                        principalTable: "integration_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "integration_credentials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IntegrationProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    CredentialKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    EncryptedValue = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_credentials", x => x.Id);
                    table.ForeignKey(
                        name: "FK_integration_credentials_integration_providers_IntegrationPr~",
                        column: x => x.IntegrationProviderId,
                        principalTable: "integration_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "integration_mappings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IntegrationProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    MappingType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    LocalKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RemoteKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_mappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_integration_mappings_integration_providers_IntegrationProvi~",
                        column: x => x.IntegrationProviderId,
                        principalTable: "integration_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "integration_sync_logs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IntegrationProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    SyncType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ItemsProcessed = table.Column<int>(type: "integer", nullable: false),
                    ItemsFailed = table.Column<int>(type: "integer", nullable: false),
                    Summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_sync_logs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_integration_sync_logs_integration_providers_IntegrationProv~",
                        column: x => x.IntegrationProviderId,
                        principalTable: "integration_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "external_order_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalProductId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExternalVariantId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: true),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    LineTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_order_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_external_order_items_external_orders_ExternalOrderId",
                        column: x => x.ExternalOrderId,
                        principalTable: "external_orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "integration_error_logs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IntegrationSyncLogId = table.Column<Guid>(type: "uuid", nullable: true),
                    IntegrationProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    EntityReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IsRetryable = table.Column<bool>(type: "boolean", nullable: false),
                    RetryCount = table.Column<int>(type: "integer", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_error_logs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_integration_error_logs_integration_providers_IntegrationPro~",
                        column: x => x.IntegrationProviderId,
                        principalTable: "integration_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_integration_error_logs_integration_sync_logs_IntegrationSyn~",
                        column: x => x.IntegrationSyncLogId,
                        principalTable: "integration_sync_logs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_external_order_items_ExternalOrderId",
                table: "external_order_items",
                column: "ExternalOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_external_orders_IntegrationProviderId_ExternalOrderId",
                table: "external_orders",
                columns: new[] { "IntegrationProviderId", "ExternalOrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_product_mappings_IntegrationProviderId_ExternalVar~",
                table: "external_product_mappings",
                columns: new[] { "IntegrationProviderId", "ExternalVariantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_product_mappings_IntegrationProviderId_ProductVari~",
                table: "external_product_mappings",
                columns: new[] { "IntegrationProviderId", "ProductVariantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integration_credentials_IntegrationProviderId_CredentialKey",
                table: "integration_credentials",
                columns: new[] { "IntegrationProviderId", "CredentialKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integration_error_logs_IntegrationProviderId",
                table: "integration_error_logs",
                column: "IntegrationProviderId");

            migrationBuilder.CreateIndex(
                name: "IX_integration_error_logs_IntegrationSyncLogId",
                table: "integration_error_logs",
                column: "IntegrationSyncLogId");

            migrationBuilder.CreateIndex(
                name: "IX_integration_error_logs_TenantId_IsRetryable_ResolvedAt",
                table: "integration_error_logs",
                columns: new[] { "TenantId", "IsRetryable", "ResolvedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_integration_mappings_IntegrationProviderId_MappingType_Loca~",
                table: "integration_mappings",
                columns: new[] { "IntegrationProviderId", "MappingType", "LocalKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integration_providers_TenantId_ProviderType",
                table: "integration_providers",
                columns: new[] { "TenantId", "ProviderType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integration_sync_logs_IntegrationProviderId",
                table: "integration_sync_logs",
                column: "IntegrationProviderId");

            migrationBuilder.CreateIndex(
                name: "IX_integration_sync_logs_TenantId_IntegrationProviderId_SyncTy~",
                table: "integration_sync_logs",
                columns: new[] { "TenantId", "IntegrationProviderId", "SyncType", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_notification_queue_TenantId_Status",
                table: "notification_queue",
                columns: new[] { "TenantId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "external_order_items");

            migrationBuilder.DropTable(
                name: "external_product_mappings");

            migrationBuilder.DropTable(
                name: "integration_credentials");

            migrationBuilder.DropTable(
                name: "integration_error_logs");

            migrationBuilder.DropTable(
                name: "integration_mappings");

            migrationBuilder.DropTable(
                name: "notification_queue");

            migrationBuilder.DropTable(
                name: "external_orders");

            migrationBuilder.DropTable(
                name: "integration_sync_logs");

            migrationBuilder.DropTable(
                name: "integration_providers");
        }
    }
}

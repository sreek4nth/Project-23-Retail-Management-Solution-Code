using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class W4_CrossShopDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "delivery_tasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskNumber = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SaleId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    IssuingShopId = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuingLegalEntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplyingShopId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplyingKind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SupplyingLocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CustomerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CustomerMobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    DeliveryAddress = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    LastFailureReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LastFailedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeliveredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeliveredByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReceivedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelledByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_tasks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "delivery_task_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliveryTaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_task_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_delivery_task_events_delivery_tasks_DeliveryTaskId",
                        column: x => x.DeliveryTaskId,
                        principalTable: "delivery_tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_task_lines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliveryTaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    LineNumber = table.Column<int>(type: "integer", nullable: false),
                    SaleItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Sku = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_task_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_delivery_task_lines_delivery_tasks_DeliveryTaskId",
                        column: x => x.DeliveryTaskId,
                        principalTable: "delivery_tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_task_events_DeliveryTaskId",
                table: "delivery_task_events",
                column: "DeliveryTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_task_events_TenantId_DeliveryTaskId_At",
                table: "delivery_task_events",
                columns: new[] { "TenantId", "DeliveryTaskId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_task_lines_DeliveryTaskId",
                table: "delivery_task_lines",
                column: "DeliveryTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_task_lines_TenantId_SaleItemId",
                table: "delivery_task_lines",
                columns: new[] { "TenantId", "SaleItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_tasks_TenantId_IssuingShopId_State",
                table: "delivery_tasks",
                columns: new[] { "TenantId", "IssuingShopId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_tasks_TenantId_SaleId",
                table: "delivery_tasks",
                columns: new[] { "TenantId", "SaleId" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_tasks_TenantId_SupplyingShopId_State",
                table: "delivery_tasks",
                columns: new[] { "TenantId", "SupplyingShopId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_tasks_TenantId_TaskNumber",
                table: "delivery_tasks",
                columns: new[] { "TenantId", "TaskNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delivery_task_events");

            migrationBuilder.DropTable(
                name: "delivery_task_lines");

            migrationBuilder.DropTable(
                name: "delivery_tasks");
        }
    }
}

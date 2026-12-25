using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Production.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Production : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "production");

            migrationBuilder.CreateTable(
                name: "Bom",
                schema: "production",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bom", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "production",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    CorrelationId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    OccurredDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProcessedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessage", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProductionOrder",
                schema: "production",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Unit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    CompletedQuantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PlannedStart = table.Column<DateOnly>(type: "date", nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CompletedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionOrder", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BomLine",
                schema: "production",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BomId = table.Column<long>(type: "bigint", nullable: false),
                    ComponentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BomLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BomLine_Bom_BomId",
                        column: x => x.BomId,
                        principalSchema: "production",
                        principalTable: "Bom",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OrderComponent",
                schema: "production",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    ComponentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ComponentNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ComponentName = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Unit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PerUnit = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    ActualQuantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderComponent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderComponent_ProductionOrder_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "production",
                        principalTable: "ProductionOrder",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ProductionOutput",
                schema: "production",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    OutputDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsFinal = table.Column<bool>(type: "boolean", nullable: false),
                    BooksStock = table.Column<bool>(type: "boolean", nullable: false),
                    UnitCost = table.Column<decimal>(type: "numeric(18,6)", nullable: true),
                    BookedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReversedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReverseReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReversalBookedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Extensions = table.Column<string>(type: "jsonb", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionOutput", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductionOutput_ProductionOrder_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "production",
                        principalTable: "ProductionOrder",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OutputComponent",
                schema: "production",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OutputId = table.Column<long>(type: "bigint", nullable: false),
                    OrderComponentId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Extensions = table.Column<string>(type: "jsonb", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutputComponent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OutputComponent_OrderComponent_OrderComponentId",
                        column: x => x.OrderComponentId,
                        principalSchema: "production",
                        principalTable: "OrderComponent",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OutputComponent_ProductionOutput_OutputId",
                        column: x => x.OutputId,
                        principalSchema: "production",
                        principalTable: "ProductionOutput",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bom_AppId",
                schema: "production",
                table: "Bom",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Bom_CompanyId",
                schema: "production",
                table: "Bom",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Bom_CompanyId_ItemId",
                schema: "production",
                table: "Bom",
                columns: new[] { "CompanyId", "ItemId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_BomLine_AppId",
                schema: "production",
                table: "BomLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BomLine_BomId_ComponentId",
                schema: "production",
                table: "BomLine",
                columns: new[] { "BomId", "ComponentId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_BomLine_CompanyId",
                schema: "production",
                table: "BomLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_BomLine_CompanyId_ComponentId",
                schema: "production",
                table: "BomLine",
                columns: new[] { "CompanyId", "ComponentId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderComponent_AppId",
                schema: "production",
                table: "OrderComponent",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderComponent_CompanyId",
                schema: "production",
                table: "OrderComponent",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderComponent_OrderId_ComponentId",
                schema: "production",
                table: "OrderComponent",
                columns: new[] { "OrderId", "ComponentId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "production",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "production",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_OutputComponent_AppId",
                schema: "production",
                table: "OutputComponent",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutputComponent_CompanyId",
                schema: "production",
                table: "OutputComponent",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OutputComponent_OrderComponentId",
                schema: "production",
                table: "OutputComponent",
                column: "OrderComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_OutputComponent_OutputId_OrderComponentId",
                schema: "production",
                table: "OutputComponent",
                columns: new[] { "OutputId", "OrderComponentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOrder_AppId",
                schema: "production",
                table: "ProductionOrder",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOrder_CompanyId",
                schema: "production",
                table: "ProductionOrder",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOrder_CompanyId_ItemId",
                schema: "production",
                table: "ProductionOrder",
                columns: new[] { "CompanyId", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOrder_CompanyId_Number",
                schema: "production",
                table: "ProductionOrder",
                columns: new[] { "CompanyId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOrder_CompanyId_Status_DueDate",
                schema: "production",
                table: "ProductionOrder",
                columns: new[] { "CompanyId", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOutput_AppId",
                schema: "production",
                table: "ProductionOutput",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOutput_CompanyId",
                schema: "production",
                table: "ProductionOutput",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOutput_OrderId",
                schema: "production",
                table: "ProductionOutput",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOutput_Waiting",
                schema: "production",
                table: "ProductionOutput",
                column: "CompanyId",
                filter: "\"BooksStock\" AND ((\"ReversedDate\" IS NULL AND \"BookedDate\" IS NULL) OR (\"ReversedDate\" IS NOT NULL AND \"ReversalBookedDate\" IS NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BomLine",
                schema: "production");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "production");

            migrationBuilder.DropTable(
                name: "OutputComponent",
                schema: "production");

            migrationBuilder.DropTable(
                name: "Bom",
                schema: "production");

            migrationBuilder.DropTable(
                name: "OrderComponent",
                schema: "production");

            migrationBuilder.DropTable(
                name: "ProductionOutput",
                schema: "production");

            migrationBuilder.DropTable(
                name: "ProductionOrder",
                schema: "production");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Stock.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Stock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "stock");

            migrationBuilder.CreateTable(
                name: "Location",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_Location", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "stock",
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
                name: "StockBooking",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Key = table.Column<Guid>(type: "uuid", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockBooking", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StockSetting",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReorderLevel = table.Column<decimal>(type: "numeric(14,3)", nullable: true),
                    TargetLevel = table.Column<decimal>(type: "numeric(14,3)", nullable: true),
                    AverageCost = table.Column<decimal>(type: "numeric(18,6)", nullable: true),
                    IsLow = table.Column<bool>(type: "boolean", nullable: false),
                    LeftOut = table.Column<bool>(type: "boolean", nullable: false),
                    ReorderRevision = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_StockSetting", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StockLevel",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    LocationId = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_StockLevel", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockLevel_Location_LocationId",
                        column: x => x.LocationId,
                        principalSchema: "stock",
                        principalTable: "Location",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockMovement",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    LocationId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Balance = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    UnitCost = table.Column<decimal>(type: "numeric(18,6)", nullable: true),
                    MovementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ReferenceType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferenceLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EventId = table.Column<Guid>(type: "uuid", nullable: true),
                    LineNo = table.Column<int>(type: "integer", nullable: false),
                    Extensions = table.Column<string>(type: "jsonb", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovement", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockMovement_Location_LocationId",
                        column: x => x.LocationId,
                        principalSchema: "stock",
                        principalTable: "Location",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockReservation",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    LocationId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockReservation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockReservation_Location_LocationId",
                        column: x => x.LocationId,
                        principalSchema: "stock",
                        principalTable: "Location",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Stocktake",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    LocationId = table.Column<long>(type: "bigint", nullable: false),
                    CountDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PostedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CountedLines = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("PK_Stocktake", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Stocktake_Location_LocationId",
                        column: x => x.LocationId,
                        principalSchema: "stock",
                        principalTable: "Location",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StocktakeLine",
                schema: "stock",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    StocktakeId = table.Column<long>(type: "bigint", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Expected = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Counted = table.Column<decimal>(type: "numeric(14,3)", nullable: true),
                    MovementId = table.Column<Guid>(type: "uuid", nullable: true),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StocktakeLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StocktakeLine_Stocktake_StocktakeId",
                        column: x => x.StocktakeId,
                        principalSchema: "stock",
                        principalTable: "Stocktake",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Location_AppId",
                schema: "stock",
                table: "Location",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Location_CompanyId",
                schema: "stock",
                table: "Location",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Location_CompanyId_Code",
                schema: "stock",
                table: "Location",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_Location_Default",
                schema: "stock",
                table: "Location",
                column: "CompanyId",
                unique: true,
                filter: "\"IsDefault\" AND \"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "stock",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "stock",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_StockBooking_AppId",
                schema: "stock",
                table: "StockBooking",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockBooking_CompanyId",
                schema: "stock",
                table: "StockBooking",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBooking_CompanyId_Key",
                schema: "stock",
                table: "StockBooking",
                columns: new[] { "CompanyId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockLevel_AppId",
                schema: "stock",
                table: "StockLevel",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockLevel_CompanyId",
                schema: "stock",
                table: "StockLevel",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StockLevel_CompanyId_ItemId_LocationId",
                schema: "stock",
                table: "StockLevel",
                columns: new[] { "CompanyId", "ItemId", "LocationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockLevel_LocationId",
                schema: "stock",
                table: "StockLevel",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_AppId",
                schema: "stock",
                table: "StockMovement",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_CompanyId",
                schema: "stock",
                table: "StockMovement",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_CompanyId_CreateDate",
                schema: "stock",
                table: "StockMovement",
                columns: new[] { "CompanyId", "CreateDate" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_CompanyId_EventId_ItemId_LocationId_LineNo",
                schema: "stock",
                table: "StockMovement",
                columns: new[] { "CompanyId", "EventId", "ItemId", "LocationId", "LineNo" },
                unique: true,
                filter: "\"EventId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_CompanyId_ItemId_Id",
                schema: "stock",
                table: "StockMovement",
                columns: new[] { "CompanyId", "ItemId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_CompanyId_ReferenceType_ReferenceId",
                schema: "stock",
                table: "StockMovement",
                columns: new[] { "CompanyId", "ReferenceType", "ReferenceId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_LocationId",
                schema: "stock",
                table: "StockMovement",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockReservation_AppId",
                schema: "stock",
                table: "StockReservation",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockReservation_CompanyId",
                schema: "stock",
                table: "StockReservation",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StockReservation_CompanyId_ItemId",
                schema: "stock",
                table: "StockReservation",
                columns: new[] { "CompanyId", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockReservation_CompanyId_OrderId_OrderLineId",
                schema: "stock",
                table: "StockReservation",
                columns: new[] { "CompanyId", "OrderId", "OrderLineId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockReservation_LocationId",
                schema: "stock",
                table: "StockReservation",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSetting_AppId",
                schema: "stock",
                table: "StockSetting",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockSetting_CompanyId",
                schema: "stock",
                table: "StockSetting",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSetting_CompanyId_ItemId",
                schema: "stock",
                table: "StockSetting",
                columns: new[] { "CompanyId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Stocktake_AppId",
                schema: "stock",
                table: "Stocktake",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Stocktake_CompanyId",
                schema: "stock",
                table: "Stocktake",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Stocktake_LocationId",
                schema: "stock",
                table: "Stocktake",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_Stocktake_Open",
                schema: "stock",
                table: "Stocktake",
                columns: new[] { "CompanyId", "LocationId" },
                unique: true,
                filter: "\"Status\" = 'Open' AND \"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_StocktakeLine_AppId",
                schema: "stock",
                table: "StocktakeLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StocktakeLine_CompanyId",
                schema: "stock",
                table: "StocktakeLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StocktakeLine_StocktakeId_ItemId",
                schema: "stock",
                table: "StocktakeLine",
                columns: new[] { "StocktakeId", "ItemId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "StockBooking",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "StockLevel",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "StockMovement",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "StockReservation",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "StockSetting",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "StocktakeLine",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "Stocktake",
                schema: "stock");

            migrationBuilder.DropTable(
                name: "Location",
                schema: "stock");
        }
    }
}

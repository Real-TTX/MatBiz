using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Tracking.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "tracking");

            migrationBuilder.CreateTable(
                name: "Batch",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    BestBefore = table.Column<DateOnly>(type: "date", nullable: true),
                    ProducedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    SupplierBatch = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsBlocked = table.Column<bool>(type: "boolean", nullable: false),
                    BlockReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    WarnedDate = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_Batch", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ItemTracking",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Mode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    BestBeforeRequired = table.Column<bool>(type: "boolean", nullable: false),
                    WarnDays = table.Column<int>(type: "integer", nullable: true),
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
                    table.PrimaryKey("PK_ItemTracking", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "tracking",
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
                name: "TrackingClaim",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    OrderAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    LineAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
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
                    table.PrimaryKey("PK_TrackingClaim", x => x.Id);
                    table.CheckConstraint("CK_TrackingClaim_Positive", "\"Quantity\" > 0");
                });

            migrationBuilder.CreateTable(
                name: "TrackingPosition",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrackingPosition", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BatchLevel",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    BatchId = table.Column<long>(type: "bigint", nullable: false),
                    LocationAppId = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("PK_BatchLevel", x => x.Id);
                    table.CheckConstraint("CK_BatchLevel_NotNegative", "\"Quantity\" >= 0");
                    table.ForeignKey(
                        name: "FK_BatchLevel_Batch_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "tracking",
                        principalTable: "Batch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Serial",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    BatchId = table.Column<long>(type: "bigint", nullable: true),
                    LocationAppId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_Serial", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Serial_Batch_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "tracking",
                        principalTable: "Batch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrackingEntry",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    MovementAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    LocationAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    LocationName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    BatchId = table.Column<long>(type: "bigint", nullable: true),
                    SerialId = table.Column<long>(type: "bigint", nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LineAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Booking = table.Column<Guid>(type: "uuid", nullable: true),
                    MovementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BookedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PairMovementAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversalOfId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReplacedById = table.Column<Guid>(type: "uuid", nullable: true),
                    Wanted = table.Column<string>(type: "text", nullable: true),
                    Unnamed = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    ReasonKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReasonArgs = table.Column<string>(type: "text", nullable: true),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrackingEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TrackingEntry_Batch_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "tracking",
                        principalTable: "Batch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrackingEntry_Serial_SerialId",
                        column: x => x.SerialId,
                        principalSchema: "tracking",
                        principalTable: "Serial",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Batch_AppId",
                schema: "tracking",
                table: "Batch",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Batch_CompanyId",
                schema: "tracking",
                table: "Batch",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Batch_CompanyId_BestBefore",
                schema: "tracking",
                table: "Batch",
                columns: new[] { "CompanyId", "BestBefore" },
                filter: "\"BestBefore\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Batch_CompanyId_ItemAppId_Number",
                schema: "tracking",
                table: "Batch",
                columns: new[] { "CompanyId", "ItemAppId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BatchLevel_AppId",
                schema: "tracking",
                table: "BatchLevel",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BatchLevel_BatchId_LocationAppId",
                schema: "tracking",
                table: "BatchLevel",
                columns: new[] { "BatchId", "LocationAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BatchLevel_CompanyId",
                schema: "tracking",
                table: "BatchLevel",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemTracking_AppId",
                schema: "tracking",
                table: "ItemTracking",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemTracking_CompanyId",
                schema: "tracking",
                table: "ItemTracking",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemTracking_CompanyId_ItemAppId",
                schema: "tracking",
                table: "ItemTracking",
                columns: new[] { "CompanyId", "ItemAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "tracking",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "tracking",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Serial_AppId",
                schema: "tracking",
                table: "Serial",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Serial_BatchId",
                schema: "tracking",
                table: "Serial",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_Serial_CompanyId",
                schema: "tracking",
                table: "Serial",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Serial_CompanyId_ItemAppId_Number",
                schema: "tracking",
                table: "Serial",
                columns: new[] { "CompanyId", "ItemAppId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Serial_CompanyId_Number",
                schema: "tracking",
                table: "Serial",
                columns: new[] { "CompanyId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_TrackingClaim_AppId",
                schema: "tracking",
                table: "TrackingClaim",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrackingClaim_CompanyId",
                schema: "tracking",
                table: "TrackingClaim",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingClaim_CompanyId_DocumentAppId",
                schema: "tracking",
                table: "TrackingClaim",
                columns: new[] { "CompanyId", "DocumentAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_TrackingClaim_CompanyId_ItemAppId_Number",
                schema: "tracking",
                table: "TrackingClaim",
                columns: new[] { "CompanyId", "ItemAppId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_AppId",
                schema: "tracking",
                table: "TrackingEntry",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_BatchId",
                schema: "tracking",
                table: "TrackingEntry",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_CompanyId",
                schema: "tracking",
                table: "TrackingEntry",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_CompanyId_DocumentAppId_ItemAppId",
                schema: "tracking",
                table: "TrackingEntry",
                columns: new[] { "CompanyId", "DocumentAppId", "ItemAppId" },
                filter: "\"DocumentAppId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_CompanyId_ItemAppId_Sequence",
                schema: "tracking",
                table: "TrackingEntry",
                columns: new[] { "CompanyId", "ItemAppId", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_CompanyId_MovementAppId",
                schema: "tracking",
                table: "TrackingEntry",
                columns: new[] { "CompanyId", "MovementAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_CompanyId_ReversalOfId",
                schema: "tracking",
                table: "TrackingEntry",
                columns: new[] { "CompanyId", "ReversalOfId" },
                filter: "\"ReversalOfId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_SerialId_MovementAppId",
                schema: "tracking",
                table: "TrackingEntry",
                columns: new[] { "SerialId", "MovementAppId" },
                unique: true,
                filter: "\"SerialId\" IS NOT NULL AND \"ReplacedById\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingEntry_Waiting",
                schema: "tracking",
                table: "TrackingEntry",
                columns: new[] { "CompanyId", "MovementAppId" },
                unique: true,
                filter: "\"ReplacedById\" IS NULL AND \"State\" IN ('Open', 'Conflict')");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingPosition_AppId",
                schema: "tracking",
                table: "TrackingPosition",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrackingPosition_CompanyId",
                schema: "tracking",
                table: "TrackingPosition",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_TrackingPosition_CompanyId_ItemAppId",
                schema: "tracking",
                table: "TrackingPosition",
                columns: new[] { "CompanyId", "ItemAppId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BatchLevel",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "ItemTracking",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "TrackingClaim",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "TrackingEntry",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "TrackingPosition",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "Serial",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "Batch",
                schema: "tracking");
        }
    }
}

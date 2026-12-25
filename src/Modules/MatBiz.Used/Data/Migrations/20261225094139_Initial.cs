using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Used.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "used");

            migrationBuilder.CreateTable(
                name: "MarginGap",
                schema: "used",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SupplyDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TaxDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Steps = table.Column<string>(type: "jsonb", nullable: true),
                    LineAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ItemNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", nullable: false),
                    SalePrice = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    RatePercent = table.Column<decimal>(type: "numeric(9,4)", nullable: true),
                    Reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PurchasePrice = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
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
                    table.PrimaryKey("PK_MarginGap", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MarginRecord",
                schema: "used",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SourceAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    LineAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SupplyDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TaxDay = table.Column<DateOnly>(type: "date", nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ItemNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", nullable: false),
                    Discount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    SalePrice = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PurchasePrice = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Margin = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    MarginNet = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    MarginVat = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    RatePercent = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    VoucherAppId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_MarginRecord", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "used",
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
                name: "PieceSale",
                schema: "used",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    LineAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    TakenBack = table.Column<bool>(type: "boolean", nullable: false),
                    ClosedByVoucherAppId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_PieceSale", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UsedItem",
                schema: "used",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Condition = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ConditionNote = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    SerialNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsUnique = table.Column<bool>(type: "boolean", nullable: false),
                    UniqueSince = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MarginScheme = table.Column<bool>(type: "boolean", nullable: false),
                    PurchasePrice = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    PurchaseDate = table.Column<DateOnly>(type: "date", nullable: true),
                    VoucherAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    VoucherNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SoldDocumentAppId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_UsedItem", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VoucherLine",
                schema: "used",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    VoucherAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    BeforePrice = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    BeforeDate = table.Column<DateOnly>(type: "date", nullable: true),
                    BeforeVoucherAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    BeforeVoucherNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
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
                    table.PrimaryKey("PK_VoucherLine", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MarginGap_AppId",
                schema: "used",
                table: "MarginGap",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MarginGap_CompanyId",
                schema: "used",
                table: "MarginGap",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_MarginGap_CompanyId_LineAppId",
                schema: "used",
                table: "MarginGap",
                columns: new[] { "CompanyId", "LineAppId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_AppId",
                schema: "used",
                table: "MarginRecord",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_CompanyId",
                schema: "used",
                table: "MarginRecord",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_CompanyId_DocumentDate",
                schema: "used",
                table: "MarginRecord",
                columns: new[] { "CompanyId", "DocumentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_CompanyId_InvoiceAppId",
                schema: "used",
                table: "MarginRecord",
                columns: new[] { "CompanyId", "InvoiceAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_CompanyId_LineAppId_SourceAppId",
                schema: "used",
                table: "MarginRecord",
                columns: new[] { "CompanyId", "LineAppId", "SourceAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_CompanyId_SupplyDate",
                schema: "used",
                table: "MarginRecord",
                columns: new[] { "CompanyId", "SupplyDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_CompanyId_TaxDay",
                schema: "used",
                table: "MarginRecord",
                columns: new[] { "CompanyId", "TaxDay" });

            migrationBuilder.CreateIndex(
                name: "IX_MarginRecord_CompanyId_VoucherAppId",
                schema: "used",
                table: "MarginRecord",
                columns: new[] { "CompanyId", "VoucherAppId" },
                filter: "\"VoucherAppId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "used",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "used",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PieceSale_AppId",
                schema: "used",
                table: "PieceSale",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PieceSale_CompanyId",
                schema: "used",
                table: "PieceSale",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PieceSale_CompanyId_ItemAppId",
                schema: "used",
                table: "PieceSale",
                columns: new[] { "CompanyId", "ItemAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_PieceSale_CompanyId_LineAppId",
                schema: "used",
                table: "PieceSale",
                columns: new[] { "CompanyId", "LineAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UsedItem_AppId",
                schema: "used",
                table: "UsedItem",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UsedItem_CompanyId",
                schema: "used",
                table: "UsedItem",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_UsedItem_CompanyId_SerialNumber",
                schema: "used",
                table: "UsedItem",
                columns: new[] { "CompanyId", "SerialNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_VoucherLine_AppId",
                schema: "used",
                table: "VoucherLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VoucherLine_CompanyId",
                schema: "used",
                table: "VoucherLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_VoucherLine_CompanyId_VoucherAppId_ItemAppId",
                schema: "used",
                table: "VoucherLine",
                columns: new[] { "CompanyId", "VoucherAppId", "ItemAppId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MarginGap",
                schema: "used");

            migrationBuilder.DropTable(
                name: "MarginRecord",
                schema: "used");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "used");

            migrationBuilder.DropTable(
                name: "PieceSale",
                schema: "used");

            migrationBuilder.DropTable(
                name: "UsedItem",
                schema: "used");

            migrationBuilder.DropTable(
                name: "VoucherLine",
                schema: "used");
        }
    }
}

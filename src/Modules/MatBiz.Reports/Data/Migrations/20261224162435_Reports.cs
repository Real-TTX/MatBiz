using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Reports.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Reports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "reports");

            migrationBuilder.CreateTable(
                name: "Fact",
                schema: "reports",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    FactDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ComparedFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Step = table.Column<short>(type: "smallint", nullable: false),
                    Part = table.Column<int>(type: "integer", nullable: false),
                    Reference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ItemNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ItemName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    TaxCase = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    TaxPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: true),
                    Documents = table.Column<short>(type: "smallint", nullable: false),
                    Stands = table.Column<bool>(type: "boolean", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Fact", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "reports",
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
                name: "ReadMark",
                schema: "reports",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: false),
                    DoneDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReadMark", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "View",
                schema: "reports",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OwnerAccountId = table.Column<long>(type: "bigint", nullable: false),
                    Shared = table.Column<bool>(type: "boolean", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Definition = table.Column<string>(type: "jsonb", nullable: false),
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
                    table.PrimaryKey("PK_View", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Fact_AppId",
                schema: "reports",
                table: "Fact",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Fact_CompanyId",
                schema: "reports",
                table: "Fact",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Fact_CompanyId_ContactAppId_FactDate",
                schema: "reports",
                table: "Fact",
                columns: new[] { "CompanyId", "ContactAppId", "FactDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Fact_CompanyId_ItemAppId_FactDate",
                schema: "reports",
                table: "Fact",
                columns: new[] { "CompanyId", "ItemAppId", "FactDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Fact_CompanyId_Kind_DocumentAppId_Step_Part",
                schema: "reports",
                table: "Fact",
                columns: new[] { "CompanyId", "Kind", "DocumentAppId", "Step", "Part" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Fact_CompanyId_Kind_FactDate",
                schema: "reports",
                table: "Fact",
                columns: new[] { "CompanyId", "Kind", "FactDate" })
                .Annotation("Npgsql:IndexInclude", new[] { "Amount", "Currency", "Documents", "Stands", "ComparedFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "reports",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "reports",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ReadMark_AppId",
                schema: "reports",
                table: "ReadMark",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReadMark_CompanyId",
                schema: "reports",
                table: "ReadMark",
                column: "CompanyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_View_AppId",
                schema: "reports",
                table: "View",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_View_CompanyId",
                schema: "reports",
                table: "View",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_View_CompanyId_OwnerAccountId_Name",
                schema: "reports",
                table: "View",
                columns: new[] { "CompanyId", "OwnerAccountId", "Name" },
                unique: true,
                filter: "NOT \"Shared\" AND \"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_View_Shared",
                schema: "reports",
                table: "View",
                columns: new[] { "CompanyId", "Name" },
                unique: true,
                filter: "\"Shared\" AND \"UpdateState\" <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Fact",
                schema: "reports");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "reports");

            migrationBuilder.DropTable(
                name: "ReadMark",
                schema: "reports");

            migrationBuilder.DropTable(
                name: "View",
                schema: "reports");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Invoicing.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Invoicing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "invoicing");

            migrationBuilder.CreateTable(
                name: "InvoiceBalance",
                schema: "invoicing",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    InvoiceAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Payable = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Credited = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PaidAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Settled = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    OpenAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PaidDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DunningLevel = table.Column<int>(type: "integer", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_InvoiceBalance", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "invoicing",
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

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceBalance_AppId",
                schema: "invoicing",
                table: "InvoiceBalance",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceBalance_CompanyId",
                schema: "invoicing",
                table: "InvoiceBalance",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceBalance_CompanyId_DueDate",
                schema: "invoicing",
                table: "InvoiceBalance",
                columns: new[] { "CompanyId", "DueDate" },
                filter: "\"OpenAmount\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceBalance_CompanyId_InvoiceAppId",
                schema: "invoicing",
                table: "InvoiceBalance",
                columns: new[] { "CompanyId", "InvoiceAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "invoicing",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "invoicing",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InvoiceBalance",
                schema: "invoicing");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "invoicing");
        }
    }
}

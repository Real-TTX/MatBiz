using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Tax.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Tax : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "tax");

            migrationBuilder.CreateTable(
                name: "CaseNote",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    NoteKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    De = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    En = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_CaseNote", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CaseSetting",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CaseKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    NoteDe = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NoteEn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NoteKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Reporting = table.Column<string>(type: "jsonb", nullable: true),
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
                    table.PrimaryKey("PK_CaseSetting", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "tax",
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
                name: "Rate",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    RateClass = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_Rate", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Return",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Period = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    FormYear = table.Column<int>(type: "integer", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    NoInputTax = table.Column<bool>(type: "boolean", nullable: false),
                    Figures = table.Column<string>(type: "jsonb", nullable: false),
                    OutputTax = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    InputTax = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Payable = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    FinalizedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinalizedBy = table.Column<long>(type: "bigint", nullable: true),
                    SubmittedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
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
                    table.PrimaryKey("PK_Return", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReturnEntry",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReturnId = table.Column<long>(type: "bigint", nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Partner = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CaseKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    Field = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Base = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Tax = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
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
                    table.PrimaryKey("PK_ReturnEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReturnEntry_Return_ReturnId",
                        column: x => x.ReturnId,
                        principalSchema: "tax",
                        principalTable: "Return",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CaseNote_AppId",
                schema: "tax",
                table: "CaseNote",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaseNote_CompanyId",
                schema: "tax",
                table: "CaseNote",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseNote_CompanyId_NoteKey",
                schema: "tax",
                table: "CaseNote",
                columns: new[] { "CompanyId", "NoteKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaseSetting_AppId",
                schema: "tax",
                table: "CaseSetting",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaseSetting_CompanyId",
                schema: "tax",
                table: "CaseSetting",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseSetting_CompanyId_CaseKey",
                schema: "tax",
                table: "CaseSetting",
                columns: new[] { "CompanyId", "CaseKey" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "tax",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "tax",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Rate_AppId",
                schema: "tax",
                table: "Rate",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Rate_CompanyId",
                schema: "tax",
                table: "Rate",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Rate_CompanyId_Country_RateClass_ValidFrom",
                schema: "tax",
                table: "Rate",
                columns: new[] { "CompanyId", "Country", "RateClass", "ValidFrom" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_Return_AppId",
                schema: "tax",
                table: "Return",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Return_CompanyId",
                schema: "tax",
                table: "Return",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Return_CompanyId_Year_Period_Sequence",
                schema: "tax",
                table: "Return",
                columns: new[] { "CompanyId", "Year", "Period", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReturnEntry_AppId",
                schema: "tax",
                table: "ReturnEntry",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReturnEntry_CompanyId",
                schema: "tax",
                table: "ReturnEntry",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ReturnEntry_ReturnId_Field_EntryDate",
                schema: "tax",
                table: "ReturnEntry",
                columns: new[] { "ReturnId", "Field", "EntryDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CaseNote",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "CaseSetting",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "Rate",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "ReturnEntry",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "Return",
                schema: "tax");
        }
    }
}

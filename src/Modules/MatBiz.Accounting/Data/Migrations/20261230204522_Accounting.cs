using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Accounting.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Accounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "accounting");

            migrationBuilder.CreateTable(
                name: "Account",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TaxRole = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    TaxCase = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    TaxPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: true),
                    IsSystem = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_Account", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Books",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Chart = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AccountLength = table.Column<int>(type: "integer", nullable: false),
                    BookFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    AutoPost = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_Books", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EntryDraft",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    UnpostedId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_EntryDraft", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JournalEntry",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TaxDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ReferenceType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferenceLabel = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    EventId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversesId = table.Column<long>(type: "bigint", nullable: true),
                    SourceKey = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    SourceRun = table.Column<int>(type: "integer", nullable: false),
                    SourceDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Party = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    Total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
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
                    table.PrimaryKey("PK_JournalEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JournalEntry_JournalEntry_ReversesId",
                        column: x => x.ReversesId,
                        principalSchema: "accounting",
                        principalTable: "JournalEntry",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "accounting",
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
                name: "Period",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ClosedById = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_Period", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PostingRule",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Place = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_PostingRule", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostingRule_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "accounting",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EntryDraftLine",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DraftId = table.Column<long>(type: "bigint", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Debit = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Credit = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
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
                    table.PrimaryKey("PK_EntryDraftLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EntryDraftLine_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "accounting",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EntryDraftLine_EntryDraft_DraftId",
                        column: x => x.DraftId,
                        principalSchema: "accounting",
                        principalTable: "EntryDraft",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JournalLine",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EntryId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Debit = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Credit = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TaxRole = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    TaxCase = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    TaxPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: true),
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
                    table.PrimaryKey("PK_JournalLine", x => x.Id);
                    table.CheckConstraint("CK_JournalLine_OneSide", "\"Debit\" >= 0 AND \"Credit\" >= 0 AND (\"Debit\" = 0) <> (\"Credit\" = 0)");
                    table.ForeignKey(
                        name: "FK_JournalLine_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "accounting",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JournalLine_JournalEntry_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "accounting",
                        principalTable: "JournalEntry",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Unposted",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SourceKey = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: true),
                    EventType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    TaxDay = table.Column<DateOnly>(type: "date", nullable: false),
                    ReferenceType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferenceLabel = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Place = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    EntryId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_Unposted", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Unposted_JournalEntry_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "accounting",
                        principalTable: "JournalEntry",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Account_AppId",
                schema: "accounting",
                table: "Account",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Account_CompanyId",
                schema: "accounting",
                table: "Account",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Account_CompanyId_Number",
                schema: "accounting",
                table: "Account",
                columns: new[] { "CompanyId", "Number" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_Books_AppId",
                schema: "accounting",
                table: "Books",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Books_CompanyId",
                schema: "accounting",
                table: "Books",
                column: "CompanyId",
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_EntryDraft_AppId",
                schema: "accounting",
                table: "EntryDraft",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EntryDraft_CompanyId",
                schema: "accounting",
                table: "EntryDraft",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_EntryDraftLine_AccountId",
                schema: "accounting",
                table: "EntryDraftLine",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_EntryDraftLine_AppId",
                schema: "accounting",
                table: "EntryDraftLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EntryDraftLine_CompanyId",
                schema: "accounting",
                table: "EntryDraftLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_EntryDraftLine_DraftId",
                schema: "accounting",
                table: "EntryDraftLine",
                column: "DraftId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_AppId",
                schema: "accounting",
                table: "JournalEntry",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_CompanyId",
                schema: "accounting",
                table: "JournalEntry",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_CompanyId_EntryDate",
                schema: "accounting",
                table: "JournalEntry",
                columns: new[] { "CompanyId", "EntryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_CompanyId_Number",
                schema: "accounting",
                table: "JournalEntry",
                columns: new[] { "CompanyId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_CompanyId_ReferenceId",
                schema: "accounting",
                table: "JournalEntry",
                columns: new[] { "CompanyId", "ReferenceId" });

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_CompanyId_SourceKey_SourceRun",
                schema: "accounting",
                table: "JournalEntry",
                columns: new[] { "CompanyId", "SourceKey", "SourceRun" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_CompanyId_TaxDay",
                schema: "accounting",
                table: "JournalEntry",
                columns: new[] { "CompanyId", "TaxDay" });

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_EventId",
                schema: "accounting",
                table: "JournalEntry",
                column: "EventId",
                unique: true,
                filter: "\"EventId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntry_ReversesId",
                schema: "accounting",
                table: "JournalEntry",
                column: "ReversesId",
                unique: true,
                filter: "\"ReversesId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLine_AccountId",
                schema: "accounting",
                table: "JournalLine",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLine_AppId",
                schema: "accounting",
                table: "JournalLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JournalLine_CompanyId",
                schema: "accounting",
                table: "JournalLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLine_EntryId_Position",
                schema: "accounting",
                table: "JournalLine",
                columns: new[] { "EntryId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "accounting",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "accounting",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Period_AppId",
                schema: "accounting",
                table: "Period",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Period_CompanyId",
                schema: "accounting",
                table: "Period",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Period_CompanyId_Year_Month",
                schema: "accounting",
                table: "Period",
                columns: new[] { "CompanyId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingRule_AccountId",
                schema: "accounting",
                table: "PostingRule",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PostingRule_AppId",
                schema: "accounting",
                table: "PostingRule",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingRule_CompanyId",
                schema: "accounting",
                table: "PostingRule",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PostingRule_CompanyId_Place",
                schema: "accounting",
                table: "PostingRule",
                columns: new[] { "CompanyId", "Place" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_Unposted_AppId",
                schema: "accounting",
                table: "Unposted",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Unposted_CompanyId",
                schema: "accounting",
                table: "Unposted",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Unposted_CompanyId_SourceKey",
                schema: "accounting",
                table: "Unposted",
                columns: new[] { "CompanyId", "SourceKey" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_Unposted_CompanyId_State_Date",
                schema: "accounting",
                table: "Unposted",
                columns: new[] { "CompanyId", "State", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_Unposted_EntryId",
                schema: "accounting",
                table: "Unposted",
                column: "EntryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Books",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "EntryDraftLine",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "JournalLine",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "Period",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "PostingRule",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "Unposted",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "EntryDraft",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "Account",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "JournalEntry",
                schema: "accounting");
        }
    }
}

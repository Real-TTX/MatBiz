using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Payments.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Payments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "payments");

            migrationBuilder.CreateTable(
                name: "DunningLevel",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    DaysAfter = table.Column<int>(type: "integer", nullable: false),
                    Fee = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ChargeInterest = table.Column<bool>(type: "boolean", nullable: false),
                    PaymentDays = table.Column<int>(type: "integer", nullable: false),
                    MailTemplate = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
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
                    table.PrimaryKey("PK_DunningLevel", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DunningNotice",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    ContactName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    NoticeDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    LevelName = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Open = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Credit = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Fee = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Interest = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PayUntil = table.Column<DateOnly>(type: "date", nullable: false),
                    Letter = table.Column<string>(type: "jsonb", nullable: false),
                    FileAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    MailTemplate = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    MailAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    MailState = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    MailTo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    MailCount = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("PK_DunningNotice", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OpenItem",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DocumentNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    CounterOfAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    ContactName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Rounding = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Paid = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Discount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    WrittenOff = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Offset = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Credited = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Open = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PaidDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    DiscountUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    DunningLevel = table.Column<int>(type: "integer", nullable: false),
                    LastDunningDate = table.Column<DateOnly>(type: "date", nullable: true),
                    LastDunningPayUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Taxes = table.Column<string>(type: "jsonb", nullable: false),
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
                    table.PrimaryKey("PK_OpenItem", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "payments",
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
                name: "Payment",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Fee = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    DunningNoticeId = table.Column<long>(type: "bigint", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Method = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Reference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    ContactName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Unallocated = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ReversesId = table.Column<long>(type: "bigint", nullable: true),
                    OriginId = table.Column<long>(type: "bigint", nullable: true),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    SourceKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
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
                    table.PrimaryKey("PK_Payment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Payment_DunningNotice_DunningNoticeId",
                        column: x => x.DunningNoticeId,
                        principalSchema: "payments",
                        principalTable: "DunningNotice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payment_Payment_OriginId",
                        column: x => x.OriginId,
                        principalSchema: "payments",
                        principalTable: "Payment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payment_Payment_ReversesId",
                        column: x => x.ReversesId,
                        principalSchema: "payments",
                        principalTable: "Payment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DunningBlock",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    OpenItemId = table.Column<long>(type: "bigint", nullable: true),
                    Until = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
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
                    table.PrimaryKey("PK_DunningBlock", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DunningBlock_OpenItem_OpenItemId",
                        column: x => x.OpenItemId,
                        principalSchema: "payments",
                        principalTable: "OpenItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DunningNoticeItem",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DunningNoticeId = table.Column<long>(type: "bigint", nullable: false),
                    OpenItemId = table.Column<long>(type: "bigint", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    LevelName = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Open = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Interest = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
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
                    table.PrimaryKey("PK_DunningNoticeItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DunningNoticeItem_DunningNotice_DunningNoticeId",
                        column: x => x.DunningNoticeId,
                        principalSchema: "payments",
                        principalTable: "DunningNotice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DunningNoticeItem_OpenItem_OpenItemId",
                        column: x => x.OpenItemId,
                        principalSchema: "payments",
                        principalTable: "OpenItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Allocation",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PaymentId = table.Column<long>(type: "bigint", nullable: false),
                    OpenItemId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Taxes = table.Column<string>(type: "jsonb", nullable: false),
                    ReversesId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_Allocation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Allocation_Allocation_ReversesId",
                        column: x => x.ReversesId,
                        principalSchema: "payments",
                        principalTable: "Allocation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Allocation_OpenItem_OpenItemId",
                        column: x => x.OpenItemId,
                        principalSchema: "payments",
                        principalTable: "OpenItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Allocation_Payment_PaymentId",
                        column: x => x.PaymentId,
                        principalSchema: "payments",
                        principalTable: "Payment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_AppId",
                schema: "payments",
                table: "Allocation",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_CompanyId",
                schema: "payments",
                table: "Allocation",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_OpenItemId",
                schema: "payments",
                table: "Allocation",
                column: "OpenItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_PaymentId",
                schema: "payments",
                table: "Allocation",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_ReversesId",
                schema: "payments",
                table: "Allocation",
                column: "ReversesId",
                unique: true,
                filter: "\"ReversesId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DunningBlock_AppId",
                schema: "payments",
                table: "DunningBlock",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DunningBlock_CompanyId",
                schema: "payments",
                table: "DunningBlock",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DunningBlock_CompanyId_ContactAppId",
                schema: "payments",
                table: "DunningBlock",
                columns: new[] { "CompanyId", "ContactAppId" },
                unique: true,
                filter: "\"ContactAppId\" IS NOT NULL AND \"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_DunningBlock_OpenItemId",
                schema: "payments",
                table: "DunningBlock",
                column: "OpenItemId",
                unique: true,
                filter: "\"OpenItemId\" IS NOT NULL AND \"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_DunningLevel_AppId",
                schema: "payments",
                table: "DunningLevel",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DunningLevel_CompanyId",
                schema: "payments",
                table: "DunningLevel",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DunningLevel_CompanyId_Level",
                schema: "payments",
                table: "DunningLevel",
                columns: new[] { "CompanyId", "Level" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_DunningNotice_AppId",
                schema: "payments",
                table: "DunningNotice",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DunningNotice_CompanyId",
                schema: "payments",
                table: "DunningNotice",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DunningNotice_CompanyId_ContactAppId",
                schema: "payments",
                table: "DunningNotice",
                columns: new[] { "CompanyId", "ContactAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_DunningNotice_CompanyId_NoticeDate",
                schema: "payments",
                table: "DunningNotice",
                columns: new[] { "CompanyId", "NoticeDate" });

            migrationBuilder.CreateIndex(
                name: "IX_DunningNotice_CompanyId_Number",
                schema: "payments",
                table: "DunningNotice",
                columns: new[] { "CompanyId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DunningNoticeItem_AppId",
                schema: "payments",
                table: "DunningNoticeItem",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DunningNoticeItem_CompanyId",
                schema: "payments",
                table: "DunningNoticeItem",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DunningNoticeItem_DunningNoticeId",
                schema: "payments",
                table: "DunningNoticeItem",
                column: "DunningNoticeId");

            migrationBuilder.CreateIndex(
                name: "IX_DunningNoticeItem_OpenItemId_Level",
                schema: "payments",
                table: "DunningNoticeItem",
                columns: new[] { "OpenItemId", "Level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_AppId",
                schema: "payments",
                table: "OpenItem",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_CompanyId",
                schema: "payments",
                table: "OpenItem",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_CompanyId_ContactAppId",
                schema: "payments",
                table: "OpenItem",
                columns: new[] { "CompanyId", "ContactAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_CompanyId_CounterOfAppId",
                schema: "payments",
                table: "OpenItem",
                columns: new[] { "CompanyId", "CounterOfAppId" },
                filter: "\"CounterOfAppId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_CompanyId_DocumentAppId",
                schema: "payments",
                table: "OpenItem",
                columns: new[] { "CompanyId", "DocumentAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_CompanyId_DueDate",
                schema: "payments",
                table: "OpenItem",
                columns: new[] { "CompanyId", "DueDate" },
                filter: "\"Open\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "payments",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "payments",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_AppId",
                schema: "payments",
                table: "Payment",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payment_CompanyId",
                schema: "payments",
                table: "Payment",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Payment_CompanyId_ContactAppId",
                schema: "payments",
                table: "Payment",
                columns: new[] { "CompanyId", "ContactAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_CompanyId_PaymentDate",
                schema: "payments",
                table: "Payment",
                columns: new[] { "CompanyId", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_CompanyId_Source_SourceKey",
                schema: "payments",
                table: "Payment",
                columns: new[] { "CompanyId", "Source", "SourceKey" },
                unique: true,
                filter: "\"Source\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Payment_DunningNoticeId",
                schema: "payments",
                table: "Payment",
                column: "DunningNoticeId",
                filter: "\"DunningNoticeId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Payment_OriginId",
                schema: "payments",
                table: "Payment",
                column: "OriginId",
                filter: "\"OriginId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Payment_ReversesId",
                schema: "payments",
                table: "Payment",
                column: "ReversesId",
                unique: true,
                filter: "\"ReversesId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Allocation",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "DunningBlock",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "DunningLevel",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "DunningNoticeItem",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "Payment",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "OpenItem",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "DunningNotice",
                schema: "payments");
        }
    }
}

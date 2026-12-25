using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Subscriptions.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Subscriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "subscriptions");

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "subscriptions",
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
                name: "Subscription",
                schema: "subscriptions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Interval = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AnchorDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AnchorDay = table.Column<int>(type: "integer", nullable: false),
                    InvoicedTo = table.Column<DateOnly>(type: "date", nullable: true),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    NextRunDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    StartedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AutoIssue = table.Column<bool>(type: "boolean", nullable: false),
                    AutoSend = table.Column<bool>(type: "boolean", nullable: false),
                    StatePeriod = table.Column<bool>(type: "boolean", nullable: false),
                    PaymentTermDays = table.Column<int>(type: "integer", nullable: true),
                    CashDiscountPercent = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    CashDiscountDays = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IntroText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    ClosingText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    SourceDocumentAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ContractNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    MinimumTermMonths = table.Column<int>(type: "integer", nullable: false),
                    RenewalMonths = table.Column<int>(type: "integer", nullable: false),
                    NoticeDays = table.Column<int>(type: "integer", nullable: false),
                    CancelledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PriceMode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TaxCase = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    ExemptionReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DiscountPercent = table.Column<decimal>(type: "numeric(9,4)", nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    DiscountLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    NetAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    GrossAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CreatedCount = table.Column<int>(type: "integer", nullable: false),
                    LastRunDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    RetryAfterDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpcomingToldFor = table.Column<DateOnly>(type: "date", nullable: true),
                    ExpiringToldFor = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_Subscription", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionLine",
                schema: "subscriptions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SubscriptionId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ItemNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Name = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", nullable: false),
                    Unit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    TaxCase = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    RateClass = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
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
                    table.PrimaryKey("PK_SubscriptionLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionLine_Subscription_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalSchema: "subscriptions",
                        principalTable: "Subscription",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionRun",
                schema: "subscriptions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SubscriptionId = table.Column<long>(type: "bigint", nullable: false),
                    ScheduledDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RunDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsManual = table.Column<bool>(type: "boolean", nullable: false),
                    MailState = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    MailAttempts = table.Column<int>(type: "integer", nullable: false),
                    MailAfterDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MailError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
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
                    table.PrimaryKey("PK_SubscriptionRun", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionRun_Subscription_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalSchema: "subscriptions",
                        principalTable: "Subscription",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "subscriptions",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "subscriptions",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_AppId",
                schema: "subscriptions",
                table: "Subscription",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_CompanyId",
                schema: "subscriptions",
                table: "Subscription",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_CompanyId_ContactAppId",
                schema: "subscriptions",
                table: "Subscription",
                columns: new[] { "CompanyId", "ContactAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_CompanyId_NextRunDate",
                schema: "subscriptions",
                table: "Subscription",
                columns: new[] { "CompanyId", "NextRunDate" },
                filter: "\"NextRunDate\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLine_AppId",
                schema: "subscriptions",
                table: "SubscriptionLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLine_CompanyId",
                schema: "subscriptions",
                table: "SubscriptionLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLine_SubscriptionId_Position",
                schema: "subscriptions",
                table: "SubscriptionLine",
                columns: new[] { "SubscriptionId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionRun_AppId",
                schema: "subscriptions",
                table: "SubscriptionRun",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionRun_CompanyId",
                schema: "subscriptions",
                table: "SubscriptionRun",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionRun_CompanyId_MailState",
                schema: "subscriptions",
                table: "SubscriptionRun",
                columns: new[] { "CompanyId", "MailState" },
                filter: "\"MailState\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionRun_Created",
                schema: "subscriptions",
                table: "SubscriptionRun",
                columns: new[] { "SubscriptionId", "ScheduledDate" },
                unique: true,
                filter: "\"Status\" = 'Created'");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionRun_SubscriptionId_RunDate",
                schema: "subscriptions",
                table: "SubscriptionRun",
                columns: new[] { "SubscriptionId", "RunDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "subscriptions");

            migrationBuilder.DropTable(
                name: "SubscriptionLine",
                schema: "subscriptions");

            migrationBuilder.DropTable(
                name: "SubscriptionRun",
                schema: "subscriptions");

            migrationBuilder.DropTable(
                name: "Subscription",
                schema: "subscriptions");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Rental.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Rental : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "rental");

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "rental",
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
                name: "RentalContract",
                schema: "rental",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ContactId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContactName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Addition = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Street = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PostalCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    City = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CountryCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    BillingCycle = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AgreedDeposit = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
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
                    table.PrimaryKey("PK_RentalContract", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RentalUnit",
                schema: "rental",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    ItemName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SerialNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    OutOfService = table.Column<int>(type: "integer", nullable: false),
                    DayPrice = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    WeekPrice = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    MonthPrice = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    Deposit = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    Condition = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsAvailable = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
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
                    table.PrimaryKey("PK_RentalUnit", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RentalDeposit",
                schema: "rental",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Method = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    InvoiceTaxCase = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: true),
                    InvoiceLineId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_RentalDeposit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RentalDeposit_RentalContract_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "rental",
                        principalTable: "RentalContract",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RentalLine",
                schema: "rental",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractId = table.Column<long>(type: "bigint", nullable: false),
                    UnitId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DayPrice = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    WeekPrice = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    MonthPrice = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    Deposit = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    HandedOutOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ReturnedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ReturnState = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    AffectedQuantity = table.Column<int>(type: "integer", nullable: false),
                    ReturnNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    StockItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    StockOutDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    StockInDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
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
                    table.PrimaryKey("PK_RentalLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RentalLine_RentalContract_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "rental",
                        principalTable: "RentalContract",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RentalLine_RentalUnit_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "rental",
                        principalTable: "RentalUnit",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RentalBilling",
                schema: "rental",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContractId = table.Column<long>(type: "bigint", nullable: false),
                    LineId = table.Column<long>(type: "bigint", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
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
                    table.PrimaryKey("PK_RentalBilling", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RentalBilling_RentalContract_ContractId",
                        column: x => x.ContractId,
                        principalSchema: "rental",
                        principalTable: "RentalContract",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RentalBilling_RentalLine_LineId",
                        column: x => x.LineId,
                        principalSchema: "rental",
                        principalTable: "RentalLine",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "rental",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "rental",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalBilling_AppId",
                schema: "rental",
                table: "RentalBilling",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RentalBilling_CompanyId",
                schema: "rental",
                table: "RentalBilling",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalBilling_CompanyId_InvoiceId",
                schema: "rental",
                table: "RentalBilling",
                columns: new[] { "CompanyId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalBilling_ContractId",
                schema: "rental",
                table: "RentalBilling",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalBilling_LineId_FromDate",
                schema: "rental",
                table: "RentalBilling",
                columns: new[] { "LineId", "FromDate" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_RentalContract_AppId",
                schema: "rental",
                table: "RentalContract",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RentalContract_CompanyId",
                schema: "rental",
                table: "RentalContract",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalContract_CompanyId_ContactId",
                schema: "rental",
                table: "RentalContract",
                columns: new[] { "CompanyId", "ContactId" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalContract_CompanyId_Number",
                schema: "rental",
                table: "RentalContract",
                columns: new[] { "CompanyId", "Number" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_RentalContract_CompanyId_Status_ToDate",
                schema: "rental",
                table: "RentalContract",
                columns: new[] { "CompanyId", "Status", "ToDate" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalDeposit_AppId",
                schema: "rental",
                table: "RentalDeposit",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RentalDeposit_CompanyId",
                schema: "rental",
                table: "RentalDeposit",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalDeposit_CompanyId_InvoiceId",
                schema: "rental",
                table: "RentalDeposit",
                columns: new[] { "CompanyId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalDeposit_ContractId",
                schema: "rental",
                table: "RentalDeposit",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalLine_AppId",
                schema: "rental",
                table: "RentalLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RentalLine_CompanyId",
                schema: "rental",
                table: "RentalLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalLine_ContractId",
                schema: "rental",
                table: "RentalLine",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalLine_UnitId_FromDate_ToDate",
                schema: "rental",
                table: "RentalLine",
                columns: new[] { "UnitId", "FromDate", "ToDate" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalUnit_AppId",
                schema: "rental",
                table: "RentalUnit",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RentalUnit_CompanyId",
                schema: "rental",
                table: "RentalUnit",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RentalUnit_CompanyId_ItemId",
                schema: "rental",
                table: "RentalUnit",
                columns: new[] { "CompanyId", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalUnit_CompanyId_Name",
                schema: "rental",
                table: "RentalUnit",
                columns: new[] { "CompanyId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_RentalUnit_CompanyId_Number",
                schema: "rental",
                table: "RentalUnit",
                columns: new[] { "CompanyId", "Number" },
                unique: true,
                filter: "\"UpdateState\" <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "rental");

            migrationBuilder.DropTable(
                name: "RentalBilling",
                schema: "rental");

            migrationBuilder.DropTable(
                name: "RentalDeposit",
                schema: "rental");

            migrationBuilder.DropTable(
                name: "RentalLine",
                schema: "rental");

            migrationBuilder.DropTable(
                name: "RentalContract",
                schema: "rental");

            migrationBuilder.DropTable(
                name: "RentalUnit",
                schema: "rental");
        }
    }
}

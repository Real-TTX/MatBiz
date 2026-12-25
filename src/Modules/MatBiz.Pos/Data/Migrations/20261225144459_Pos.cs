using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Pos.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Pos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "pos");

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "pos",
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
                name: "Register",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LocationAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastClosing = table.Column<long>(type: "bigint", nullable: false),
                    LastCounted = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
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
                    table.PrimaryKey("PK_Register", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QuickKey",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RegisterId = table.Column<long>(type: "bigint", nullable: true),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Group = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("PK_QuickKey", x => x.Id);
                    table.ForeignKey(
                        name: "FK_QuickKey_Register_RegisterId",
                        column: x => x.RegisterId,
                        principalSchema: "pos",
                        principalTable: "Register",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Shift",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RegisterId = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    OpenedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    OpenedById = table.Column<long>(type: "bigint", nullable: true),
                    OpeningCash = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    ClosedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosedById = table.Column<long>(type: "bigint", nullable: true),
                    ExpectedCash = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    CountedCash = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    Difference = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    ClosingNumber = table.Column<long>(type: "bigint", nullable: true),
                    ClosingData = table.Column<string>(type: "jsonb", nullable: true),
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
                    table.PrimaryKey("PK_Shift", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Shift_Register_RegisterId",
                        column: x => x.RegisterId,
                        principalSchema: "pos",
                        principalTable: "Register",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CashMovement",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ShiftId = table.Column<long>(type: "bigint", nullable: false),
                    ShiftAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    MovedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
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
                    table.PrimaryKey("PK_CashMovement", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CashMovement_Shift_ShiftId",
                        column: x => x.ShiftId,
                        principalSchema: "pos",
                        principalTable: "Shift",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Sale",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ShiftId = table.Column<long>(type: "bigint", nullable: false),
                    RegisterId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Number = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OriginalId = table.Column<long>(type: "bigint", nullable: true),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Net = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Tax = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Rounding = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Taxes = table.Column<string>(type: "jsonb", nullable: false),
                    Tendered = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Change = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    StartedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ClientKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SignatureData = table.Column<string>(type: "jsonb", nullable: true),
                    IsTraining = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LocationAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    Goods = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TrackedItems = table.Column<Guid[]>(type: "uuid[]", nullable: false),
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
                    table.PrimaryKey("PK_Sale", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Sale_Register_RegisterId",
                        column: x => x.RegisterId,
                        principalSchema: "pos",
                        principalTable: "Register",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Sale_Sale_OriginalId",
                        column: x => x.OriginalId,
                        principalSchema: "pos",
                        principalTable: "Sale",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Sale_Shift_ShiftId",
                        column: x => x.ShiftId,
                        principalSchema: "pos",
                        principalTable: "Shift",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SalePayment",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SaleId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Given = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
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
                    table.PrimaryKey("PK_SalePayment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalePayment_Sale_SaleId",
                        column: x => x.SaleId,
                        principalSchema: "pos",
                        principalTable: "Sale",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashMovement_AppId",
                schema: "pos",
                table: "CashMovement",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashMovement_CompanyId",
                schema: "pos",
                table: "CashMovement",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CashMovement_ShiftId",
                schema: "pos",
                table: "CashMovement",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "pos",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "pos",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_QuickKey_AppId",
                schema: "pos",
                table: "QuickKey",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuickKey_CompanyId",
                schema: "pos",
                table: "QuickKey",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_QuickKey_CompanyId_RegisterId",
                schema: "pos",
                table: "QuickKey",
                columns: new[] { "CompanyId", "RegisterId" });

            migrationBuilder.CreateIndex(
                name: "IX_QuickKey_RegisterId",
                schema: "pos",
                table: "QuickKey",
                column: "RegisterId");

            migrationBuilder.CreateIndex(
                name: "IX_Register_AppId",
                schema: "pos",
                table: "Register",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Register_CompanyId",
                schema: "pos",
                table: "Register",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Register_CompanyId_Code",
                schema: "pos",
                table: "Register",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_Sale_AppId",
                schema: "pos",
                table: "Sale",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sale_CompanyId_ClientKey",
                schema: "pos",
                table: "Sale",
                columns: new[] { "CompanyId", "ClientKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sale_CompanyId_FinishedDate",
                schema: "pos",
                table: "Sale",
                columns: new[] { "CompanyId", "FinishedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Sale_CompanyId_Pending",
                schema: "pos",
                table: "Sale",
                column: "CompanyId",
                filter: "\"Goods\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_Sale_OriginalId",
                schema: "pos",
                table: "Sale",
                column: "OriginalId",
                unique: true,
                filter: "\"OriginalId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Sale_RegisterId",
                schema: "pos",
                table: "Sale",
                column: "RegisterId");

            migrationBuilder.CreateIndex(
                name: "IX_Sale_ShiftId",
                schema: "pos",
                table: "Sale",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_SalePayment_AppId",
                schema: "pos",
                table: "SalePayment",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalePayment_CompanyId",
                schema: "pos",
                table: "SalePayment",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_SalePayment_SaleId",
                schema: "pos",
                table: "SalePayment",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_Shift_AppId",
                schema: "pos",
                table: "Shift",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Shift_CompanyId",
                schema: "pos",
                table: "Shift",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Shift_CompanyId_OpenedDate",
                schema: "pos",
                table: "Shift",
                columns: new[] { "CompanyId", "OpenedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Shift_RegisterId_ClosingNumber",
                schema: "pos",
                table: "Shift",
                columns: new[] { "RegisterId", "ClosingNumber" },
                unique: true,
                filter: "\"ClosingNumber\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Shift_RegisterId_Open",
                schema: "pos",
                table: "Shift",
                column: "RegisterId",
                unique: true,
                filter: "\"State\" = 'Open' AND \"UpdateState\" <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashMovement",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "QuickKey",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "SalePayment",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "Sale",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "Shift",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "Register",
                schema: "pos");
        }
    }
}

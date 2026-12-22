using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Documents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Document",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TypeId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Phase = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    State = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    StateChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    StateReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    NumberRange = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SupplyDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SupplyDateTo = table.Column<DateOnly>(type: "date", nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Contact = table.Column<string>(type: "jsonb", nullable: true),
                    BillingAddress = table.Column<string>(type: "jsonb", nullable: true),
                    ShippingAddress = table.Column<string>(type: "jsonb", nullable: true),
                    Seller = table.Column<string>(type: "jsonb", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PriceMode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TaxCase = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExemptionReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DiscountPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    DiscountLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PaymentTermDays = table.Column<int>(type: "integer", nullable: false),
                    CashDiscountPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    CashDiscountDays = table.Column<int>(type: "integer", nullable: false),
                    Reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IntroText = table.Column<string>(type: "text", nullable: true),
                    ClosingText = table.Column<string>(type: "text", nullable: true),
                    Language = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Fields = table.Column<string>(type: "jsonb", nullable: true),
                    LinesTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    DiscountTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    NetTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TaxTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    GrossTotal = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    TaxLines = table.Column<string>(type: "jsonb", nullable: false),
                    CounterOfAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IssuedBy = table.Column<long>(type: "bigint", nullable: true),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FirstSentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    LastSentDate = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_Document", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PaymentTerm",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NetDays = table.Column<int>(type: "integer", nullable: false),
                    CashDiscountPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    CashDiscountDays = table.Column<int>(type: "integer", nullable: false),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_PaymentTerm", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DocumentLine",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ItemAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ItemNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Name = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Unit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    TaxCase = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TaxCaseOwn = table.Column<bool>(type: "boolean", nullable: false),
                    RateClass = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TaxPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    TaxCategory = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    TaxExemptionCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TaxNoteKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TaxSelfAssessed = table.Column<bool>(type: "boolean", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    SourceLineAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    Fields = table.Column<string>(type: "jsonb", nullable: true),
                    Extensions = table.Column<string>(type: "jsonb", nullable: true),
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
                    table.PrimaryKey("PK_DocumentLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentLine_Document_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "kernel",
                        principalTable: "Document",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DocumentLink",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    FromDocumentId = table.Column<long>(type: "bigint", nullable: false),
                    ToDocumentId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentLink", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentLink_Document_FromDocumentId",
                        column: x => x.FromDocumentId,
                        principalSchema: "kernel",
                        principalTable: "Document",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentLink_Document_ToDocumentId",
                        column: x => x.ToDocumentId,
                        principalSchema: "kernel",
                        principalTable: "Document",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Document_AppId",
                schema: "kernel",
                table: "Document",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Document_CompanyId",
                schema: "kernel",
                table: "Document",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Document_CompanyId_ContactAppId",
                schema: "kernel",
                table: "Document",
                columns: new[] { "CompanyId", "ContactAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_Document_CompanyId_NumberRange_Number",
                schema: "kernel",
                table: "Document",
                columns: new[] { "CompanyId", "NumberRange", "Number" },
                unique: true,
                filter: "\"Number\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Document_CompanyId_TypeId_State_DocumentDate",
                schema: "kernel",
                table: "Document",
                columns: new[] { "CompanyId", "TypeId", "State", "DocumentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Document_CounterOfAppId",
                schema: "kernel",
                table: "Document",
                column: "CounterOfAppId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLine_AppId",
                schema: "kernel",
                table: "DocumentLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLine_CompanyId",
                schema: "kernel",
                table: "DocumentLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLine_DocumentId_Position",
                schema: "kernel",
                table: "DocumentLine",
                columns: new[] { "DocumentId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLine_SourceLineAppId",
                schema: "kernel",
                table: "DocumentLine",
                column: "SourceLineAppId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLink_AppId",
                schema: "kernel",
                table: "DocumentLink",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLink_CompanyId",
                schema: "kernel",
                table: "DocumentLink",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLink_FromDocumentId_ToDocumentId_Kind",
                schema: "kernel",
                table: "DocumentLink",
                columns: new[] { "FromDocumentId", "ToDocumentId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLink_ToDocumentId",
                schema: "kernel",
                table: "DocumentLink",
                column: "ToDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTerm_AppId",
                schema: "kernel",
                table: "PaymentTerm",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTerm_CompanyId",
                schema: "kernel",
                table: "PaymentTerm",
                column: "CompanyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentLine",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "DocumentLink",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "PaymentTerm",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "Document",
                schema: "kernel");
        }
    }
}

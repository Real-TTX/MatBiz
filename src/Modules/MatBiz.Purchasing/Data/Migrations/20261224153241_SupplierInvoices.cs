using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Purchasing.Data.Migrations
{
    /// <inheritdoc />
    internal partial class SupplierInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InvoiceCheck",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    InvoiceAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Severity = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Detail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    LineId = table.Column<Guid>(type: "uuid", nullable: true),
                    OtherAppId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_InvoiceCheck", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceImport",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SupplierBy = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReportFileId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecognizerSilent = table.Column<bool>(type: "boolean", nullable: false),
                    Read = table.Column<string>(type: "jsonb", nullable: true),
                    Released = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_InvoiceImport", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceLineMatch",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    InvoiceAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: true),
                    Chosen = table.Column<bool>(type: "boolean", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Result = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    OverrideReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Approved = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_InvoiceLineMatch", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupplierInvoice",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    TypeId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CounterOfAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    Number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    ExternalNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    NumberKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ReceivedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SupplyDay = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Payable = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Credited = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Paid = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Discount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Offset = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Open = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    PaidDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DiscountPercent = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    DiscountUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Taxes = table.Column<string>(type: "jsonb", nullable: false),
                    TakenBack = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    DiscountBack = table.Column<string>(type: "jsonb", nullable: false),
                    Iban = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    ApprovalReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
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
                    table.PrimaryKey("PK_SupplierInvoice", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvoicePayment",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SupplierInvoiceId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CashDiscount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Offset = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Method = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Reference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    DiscountTaxes = table.Column<string>(type: "jsonb", nullable: false),
                    PairKey = table.Column<Guid>(type: "uuid", nullable: true),
                    OffsetWith = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversesId = table.Column<long>(type: "bigint", nullable: true),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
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
                    table.PrimaryKey("PK_InvoicePayment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InvoicePayment_InvoicePayment_ReversesId",
                        column: x => x.ReversesId,
                        principalSchema: "purchasing",
                        principalTable: "InvoicePayment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoicePayment_SupplierInvoice_SupplierInvoiceId",
                        column: x => x.SupplierInvoiceId,
                        principalSchema: "purchasing",
                        principalTable: "SupplierInvoice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceCheck_AppId",
                schema: "purchasing",
                table: "InvoiceCheck",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceCheck_CompanyId",
                schema: "purchasing",
                table: "InvoiceCheck",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceCheck_CompanyId_InvoiceAppId_Position",
                schema: "purchasing",
                table: "InvoiceCheck",
                columns: new[] { "CompanyId", "InvoiceAppId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceImport_AppId",
                schema: "purchasing",
                table: "InvoiceImport",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceImport_CompanyId",
                schema: "purchasing",
                table: "InvoiceImport",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceImport_CompanyId_DocumentAppId",
                schema: "purchasing",
                table: "InvoiceImport",
                columns: new[] { "CompanyId", "DocumentAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceImport_CompanyId_Hash",
                schema: "purchasing",
                table: "InvoiceImport",
                columns: new[] { "CompanyId", "Hash" },
                unique: true,
                filter: "NOT \"Released\"");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLineMatch_AppId",
                schema: "purchasing",
                table: "InvoiceLineMatch",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLineMatch_CompanyId",
                schema: "purchasing",
                table: "InvoiceLineMatch",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLineMatch_CompanyId_InvoiceAppId_InvoiceLineId",
                schema: "purchasing",
                table: "InvoiceLineMatch",
                columns: new[] { "CompanyId", "InvoiceAppId", "InvoiceLineId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLineMatch_CompanyId_OrderLineId",
                schema: "purchasing",
                table: "InvoiceLineMatch",
                columns: new[] { "CompanyId", "OrderLineId" },
                filter: "\"OrderLineId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayment_AppId",
                schema: "purchasing",
                table: "InvoicePayment",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayment_CompanyId",
                schema: "purchasing",
                table: "InvoicePayment",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayment_CompanyId_PairKey",
                schema: "purchasing",
                table: "InvoicePayment",
                columns: new[] { "CompanyId", "PairKey" },
                filter: "\"PairKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayment_CompanyId_PaymentDate",
                schema: "purchasing",
                table: "InvoicePayment",
                columns: new[] { "CompanyId", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayment_ReversesId",
                schema: "purchasing",
                table: "InvoicePayment",
                column: "ReversesId",
                unique: true,
                filter: "\"ReversesId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayment_SupplierInvoiceId",
                schema: "purchasing",
                table: "InvoicePayment",
                column: "SupplierInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoice_AppId",
                schema: "purchasing",
                table: "SupplierInvoice",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoice_CompanyId",
                schema: "purchasing",
                table: "SupplierInvoice",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoice_CompanyId_CounterOfAppId",
                schema: "purchasing",
                table: "SupplierInvoice",
                columns: new[] { "CompanyId", "CounterOfAppId" },
                filter: "\"CounterOfAppId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoice_CompanyId_DocumentAppId",
                schema: "purchasing",
                table: "SupplierInvoice",
                columns: new[] { "CompanyId", "DocumentAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoice_CompanyId_DueDate",
                schema: "purchasing",
                table: "SupplierInvoice",
                columns: new[] { "CompanyId", "DueDate" },
                filter: "\"Open\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoice_CompanyId_InvoiceDate",
                schema: "purchasing",
                table: "SupplierInvoice",
                columns: new[] { "CompanyId", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoice_Number",
                schema: "purchasing",
                table: "SupplierInvoice",
                columns: new[] { "CompanyId", "SupplierId", "TypeId", "NumberKey" },
                unique: true,
                filter: "\"NumberKey\" IS NOT NULL AND NOT \"Cancelled\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InvoiceCheck",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "InvoiceImport",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "InvoiceLineMatch",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "InvoicePayment",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "SupplierInvoice",
                schema: "purchasing");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Site.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Site : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "site");

            migrationBuilder.CreateTable(
                name: "BuildingSite",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ContactId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContactName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PostalCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ManagerId = table.Column<long>(type: "bigint", nullable: true),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    AcceptanceDate = table.Column<DateOnly>(type: "date", nullable: true),
                    WarrantyUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    RetentionPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    RetentionDueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReverseCharge = table.Column<bool>(type: "boolean", nullable: false),
                    PrivateCustomer = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CustomValues = table.Column<string>(type: "jsonb", nullable: true),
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
                    table.PrimaryKey("PK_BuildingSite", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "site",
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
                name: "SiteInvoice",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SiteId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    Basis = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RetentionPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    RetentionDueDate = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_SiteInvoice", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteInvoice_BuildingSite_SiteId",
                        column: x => x.SiteId,
                        principalSchema: "site",
                        principalTable: "BuildingSite",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SiteOrder",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SiteId = table.Column<long>(type: "bigint", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsChangeOrder = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_SiteOrder", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteOrder_BuildingSite_SiteId",
                        column: x => x.SiteId,
                        principalSchema: "site",
                        principalTable: "BuildingSite",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LineProgress",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SiteId = table.Column<long>(type: "bigint", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    InvoiceId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_LineProgress", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LineProgress_BuildingSite_SiteId",
                        column: x => x.SiteId,
                        principalSchema: "site",
                        principalTable: "BuildingSite",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineProgress_SiteInvoice_InvoiceId",
                        column: x => x.InvoiceId,
                        principalSchema: "site",
                        principalTable: "SiteInvoice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Measurement",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SiteId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    MeasureDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    PersonName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    InvoiceId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_Measurement", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Measurement_BuildingSite_SiteId",
                        column: x => x.SiteId,
                        principalSchema: "site",
                        principalTable: "BuildingSite",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Measurement_SiteInvoice_InvoiceId",
                        column: x => x.InvoiceId,
                        principalSchema: "site",
                        principalTable: "SiteInvoice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "MeasurementLine",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MeasurementId = table.Column<long>(type: "bigint", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Formula = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Unit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "numeric(14,4)", nullable: true),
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
                    table.PrimaryKey("PK_MeasurementLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MeasurementLine_Measurement_MeasurementId",
                        column: x => x.MeasurementId,
                        principalSchema: "site",
                        principalTable: "Measurement",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BuildingSite_AppId",
                schema: "site",
                table: "BuildingSite",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BuildingSite_CompanyId",
                schema: "site",
                table: "BuildingSite",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_BuildingSite_CompanyId_ContactId",
                schema: "site",
                table: "BuildingSite",
                columns: new[] { "CompanyId", "ContactId" });

            migrationBuilder.CreateIndex(
                name: "IX_BuildingSite_CompanyId_Number",
                schema: "site",
                table: "BuildingSite",
                columns: new[] { "CompanyId", "Number" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_BuildingSite_CompanyId_Status",
                schema: "site",
                table: "BuildingSite",
                columns: new[] { "CompanyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_BuildingSite_CustomValues",
                schema: "site",
                table: "BuildingSite",
                column: "CustomValues")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "jsonb_path_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_LineProgress_AppId",
                schema: "site",
                table: "LineProgress",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LineProgress_CompanyId",
                schema: "site",
                table: "LineProgress",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_LineProgress_InvoiceId",
                schema: "site",
                table: "LineProgress",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_LineProgress_SiteId_OrderLineId",
                schema: "site",
                table: "LineProgress",
                columns: new[] { "SiteId", "OrderLineId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_Measurement_AppId",
                schema: "site",
                table: "Measurement",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Measurement_CompanyId",
                schema: "site",
                table: "Measurement",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Measurement_InvoiceId",
                schema: "site",
                table: "Measurement",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Measurement_SiteId_MeasureDate",
                schema: "site",
                table: "Measurement",
                columns: new[] { "SiteId", "MeasureDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MeasurementLine_AppId",
                schema: "site",
                table: "MeasurementLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MeasurementLine_CompanyId",
                schema: "site",
                table: "MeasurementLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_MeasurementLine_CompanyId_OrderLineId",
                schema: "site",
                table: "MeasurementLine",
                columns: new[] { "CompanyId", "OrderLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_MeasurementLine_MeasurementId",
                schema: "site",
                table: "MeasurementLine",
                column: "MeasurementId");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "site",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "site",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteInvoice_AppId",
                schema: "site",
                table: "SiteInvoice",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SiteInvoice_CompanyId",
                schema: "site",
                table: "SiteInvoice",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteInvoice_CompanyId_DocumentId",
                schema: "site",
                table: "SiteInvoice",
                columns: new[] { "CompanyId", "DocumentId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_SiteInvoice_Draft",
                schema: "site",
                table: "SiteInvoice",
                column: "SiteId",
                unique: true,
                filter: "\"Status\" = 'Draft' AND \"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_SiteInvoice_Final",
                schema: "site",
                table: "SiteInvoice",
                columns: new[] { "SiteId", "Kind" },
                unique: true,
                filter: "\"Kind\" = 'Final' AND \"Status\" <> 'Cancelled' AND \"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_SiteOrder_AppId",
                schema: "site",
                table: "SiteOrder",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SiteOrder_CompanyId",
                schema: "site",
                table: "SiteOrder",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteOrder_CompanyId_OrderId",
                schema: "site",
                table: "SiteOrder",
                columns: new[] { "CompanyId", "OrderId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_SiteOrder_SiteId",
                schema: "site",
                table: "SiteOrder",
                column: "SiteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LineProgress",
                schema: "site");

            migrationBuilder.DropTable(
                name: "MeasurementLine",
                schema: "site");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "site");

            migrationBuilder.DropTable(
                name: "SiteOrder",
                schema: "site");

            migrationBuilder.DropTable(
                name: "Measurement",
                schema: "site");

            migrationBuilder.DropTable(
                name: "SiteInvoice",
                schema: "site");

            migrationBuilder.DropTable(
                name: "BuildingSite",
                schema: "site");
        }
    }
}

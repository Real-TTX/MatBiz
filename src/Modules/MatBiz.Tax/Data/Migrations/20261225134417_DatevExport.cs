using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Tax.Data.Migrations
{
    /// <inheritdoc />
    internal partial class DatevExport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DatevAccount",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Slot = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Account = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    Automatic = table.Column<bool>(type: "boolean", nullable: false),
                    TaxKey = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    Confirmed = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_DatevAccount", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DatevExport",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false),
                    Sources = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Bookings = table.Column<int>(type: "integer", nullable: false),
                    Records = table.Column<int>(type: "integer", nullable: false),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedByName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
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
                    table.PrimaryKey("PK_DatevExport", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DatevParty",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContactAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Account = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("PK_DatevParty", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DatevSetting",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Consultant = table.Column<int>(type: "integer", nullable: true),
                    Client = table.Column<int>(type: "integer", nullable: true),
                    FiscalYearStartMonth = table.Column<int>(type: "integer", nullable: false),
                    AccountLength = table.Column<int>(type: "integer", nullable: false),
                    Chart = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PartyMode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DebtorFrom = table.Column<int>(type: "integer", nullable: false),
                    CreditorFrom = table.Column<int>(type: "integer", nullable: false),
                    TaxDayColumns = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_DatevSetting", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DatevExportItem",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ExportId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RecordAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Account = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    PartyDay = table.Column<DateOnly>(type: "date", nullable: true),
                    Repeat = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_DatevExportItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DatevExportItem_DatevExport_ExportId",
                        column: x => x.ExportId,
                        principalSchema: "tax",
                        principalTable: "DatevExport",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DatevAccount_AppId",
                schema: "tax",
                table: "DatevAccount",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DatevAccount_CompanyId",
                schema: "tax",
                table: "DatevAccount",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DatevAccount_CompanyId_Slot",
                schema: "tax",
                table: "DatevAccount",
                columns: new[] { "CompanyId", "Slot" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_DatevExport_AppId",
                schema: "tax",
                table: "DatevExport",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DatevExport_CompanyId",
                schema: "tax",
                table: "DatevExport",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DatevExport_CompanyId_CreatedAt",
                schema: "tax",
                table: "DatevExport",
                columns: new[] { "CompanyId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DatevExportItem_AppId",
                schema: "tax",
                table: "DatevExportItem",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DatevExportItem_CompanyId",
                schema: "tax",
                table: "DatevExportItem",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DatevExportItem_CompanyId_Account",
                schema: "tax",
                table: "DatevExportItem",
                columns: new[] { "CompanyId", "Account" });

            migrationBuilder.CreateIndex(
                name: "IX_DatevExportItem_CompanyId_Kind_RecordAppId",
                schema: "tax",
                table: "DatevExportItem",
                columns: new[] { "CompanyId", "Kind", "RecordAppId" },
                unique: true,
                filter: "NOT \"Repeat\"");

            migrationBuilder.CreateIndex(
                name: "IX_DatevExportItem_ExportId",
                schema: "tax",
                table: "DatevExportItem",
                column: "ExportId");

            migrationBuilder.CreateIndex(
                name: "IX_DatevParty_AppId",
                schema: "tax",
                table: "DatevParty",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DatevParty_CompanyId",
                schema: "tax",
                table: "DatevParty",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DatevParty_CompanyId_Account",
                schema: "tax",
                table: "DatevParty",
                columns: new[] { "CompanyId", "Account" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DatevParty_CompanyId_ContactAppId_Role",
                schema: "tax",
                table: "DatevParty",
                columns: new[] { "CompanyId", "ContactAppId", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DatevSetting_AppId",
                schema: "tax",
                table: "DatevSetting",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DatevSetting_CompanyId",
                schema: "tax",
                table: "DatevSetting",
                column: "CompanyId",
                unique: true,
                filter: "\"UpdateState\" <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DatevAccount",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "DatevExportItem",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "DatevParty",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "DatevSetting",
                schema: "tax");

            migrationBuilder.DropTable(
                name: "DatevExport",
                schema: "tax");
        }
    }
}

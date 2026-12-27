using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Tax.Data.Migrations
{
    /// <inheritdoc />
    internal partial class IntegrityConfirmations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IntegrityConfirmation",
                schema: "tax",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Detail = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    TypeId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DocumentNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    NumberRange = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    NumberPeriod = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    FirstCounter = table.Column<long>(type: "bigint", nullable: true),
                    LastCounter = table.Column<long>(type: "bigint", nullable: true),
                    First = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Last = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Count = table.Column<long>(type: "bigint", nullable: false),
                    File = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConfirmedBy = table.Column<long>(type: "bigint", nullable: true),
                    ConfirmedByName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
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
                    table.PrimaryKey("PK_IntegrityConfirmation", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IntegrityConfirmation_AppId",
                schema: "tax",
                table: "IntegrityConfirmation",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IntegrityConfirmation_CompanyId",
                schema: "tax",
                table: "IntegrityConfirmation",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_IntegrityConfirmation_CompanyId_Code_Detail_DocumentAppId_F~",
                schema: "tax",
                table: "IntegrityConfirmation",
                columns: new[] { "CompanyId", "Code", "Detail", "DocumentAppId", "First", "Last" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IntegrityConfirmation_CompanyId_Day",
                schema: "tax",
                table: "IntegrityConfirmation",
                columns: new[] { "CompanyId", "Day" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IntegrityConfirmation",
                schema: "tax");
        }
    }
}

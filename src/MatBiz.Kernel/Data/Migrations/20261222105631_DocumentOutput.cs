using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class DocumentOutput : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DocumentArtifact",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Profile = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false),
                    Length = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("PK_DocumentArtifact", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrintAsset",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false),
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
                    table.PrimaryKey("PK_PrintAsset", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Stationery",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Design = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Layout = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    LogoSize = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    AccentColor = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    Signature = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    FooterColumns = table.Column<string>(type: "jsonb", nullable: true),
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
                    table.PrimaryKey("PK_Stationery", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentArtifact_AppId",
                schema: "kernel",
                table: "DocumentArtifact",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentArtifact_CompanyId",
                schema: "kernel",
                table: "DocumentArtifact",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentArtifact_DocumentAppId_Kind_Profile",
                schema: "kernel",
                table: "DocumentArtifact",
                columns: new[] { "DocumentAppId", "Kind", "Profile" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintAsset_AppId",
                schema: "kernel",
                table: "PrintAsset",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintAsset_CompanyId",
                schema: "kernel",
                table: "PrintAsset",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintAsset_CompanyId_Sha256",
                schema: "kernel",
                table: "PrintAsset",
                columns: new[] { "CompanyId", "Sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Stationery_AppId",
                schema: "kernel",
                table: "Stationery",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Stationery_CompanyId",
                schema: "kernel",
                table: "Stationery",
                column: "CompanyId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentArtifact",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "PrintAsset",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "Stationery",
                schema: "kernel");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Files : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StoredFile",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Purpose = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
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
                    table.PrimaryKey("PK_StoredFile", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Attachment",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RecordType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    RecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    StoredFileId = table.Column<long>(type: "bigint", nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("PK_Attachment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Attachment_StoredFile_StoredFileId",
                        column: x => x.StoredFileId,
                        principalSchema: "kernel",
                        principalTable: "StoredFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Attachment_AppId",
                schema: "kernel",
                table: "Attachment",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Attachment_CompanyId",
                schema: "kernel",
                table: "Attachment",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Attachment_CompanyId_RecordType_RecordId",
                schema: "kernel",
                table: "Attachment",
                columns: new[] { "CompanyId", "RecordType", "RecordId" });

            migrationBuilder.CreateIndex(
                name: "IX_Attachment_StoredFileId",
                schema: "kernel",
                table: "Attachment",
                column: "StoredFileId");

            migrationBuilder.CreateIndex(
                name: "IX_StoredFile_AppId",
                schema: "kernel",
                table: "StoredFile",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StoredFile_CompanyId",
                schema: "kernel",
                table: "StoredFile",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StoredFile_CompanyId_Sha256",
                schema: "kernel",
                table: "StoredFile",
                columns: new[] { "CompanyId", "Sha256" });

            migrationBuilder.CreateIndex(
                name: "IX_StoredFile_StorageKey",
                schema: "kernel",
                table: "StoredFile",
                column: "StorageKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Attachment",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "StoredFile",
                schema: "kernel");
        }
    }
}

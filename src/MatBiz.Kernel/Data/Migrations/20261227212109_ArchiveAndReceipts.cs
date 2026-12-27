using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class ArchiveAndReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ArchiveJob",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Artifact = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttempt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LeaseUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Server = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RemoteId = table.Column<long>(type: "bigint", nullable: true),
                    RemoteStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Error = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ErrorDetail = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("PK_ArchiveJob", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PaperReceipt",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Server = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RemoteId = table.Column<long>(type: "bigint", nullable: false),
                    RemoteModified = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Correspondent = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Gross = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Facts = table.Column<string>(type: "jsonb", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    StatusBefore = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    TakenType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TakenId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_PaperReceipt", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArchiveJob_AppId",
                schema: "kernel",
                table: "ArchiveJob",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArchiveJob_CompanyId",
                schema: "kernel",
                table: "ArchiveJob",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ArchiveJob_CompanyId_DocumentId_Artifact",
                schema: "kernel",
                table: "ArchiveJob",
                columns: new[] { "CompanyId", "DocumentId", "Artifact" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArchiveJob_CompanyId_Status_NextAttempt",
                schema: "kernel",
                table: "ArchiveJob",
                columns: new[] { "CompanyId", "Status", "NextAttempt" });

            migrationBuilder.CreateIndex(
                name: "IX_PaperReceipt_AppId",
                schema: "kernel",
                table: "PaperReceipt",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaperReceipt_CompanyId",
                schema: "kernel",
                table: "PaperReceipt",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PaperReceipt_CompanyId_Server_RemoteId",
                schema: "kernel",
                table: "PaperReceipt",
                columns: new[] { "CompanyId", "Server", "RemoteId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaperReceipt_CompanyId_Status",
                schema: "kernel",
                table: "PaperReceipt",
                columns: new[] { "CompanyId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ArchiveJob",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "PaperReceipt",
                schema: "kernel");
        }
    }
}

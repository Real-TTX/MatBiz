using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class DocumentDispatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DocumentDispatch",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    To = table.Column<string>(type: "text", nullable: true),
                    Cc = table.Column<string>(type: "text", nullable: true),
                    Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Attachments = table.Column<string>(type: "jsonb", nullable: false),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    IsAutomatic = table.Column<bool>(type: "boolean", nullable: false),
                    MailDeliveryAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ShareAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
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
                    table.PrimaryKey("PK_DocumentDispatch", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DocumentShare",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Token = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RecipientName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ExpiresDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RevokedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ViewCount = table.Column<int>(type: "integer", nullable: false),
                    LastViewDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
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
                    table.PrimaryKey("PK_DocumentShare", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDispatch_AppId",
                schema: "kernel",
                table: "DocumentDispatch",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDispatch_CompanyId",
                schema: "kernel",
                table: "DocumentDispatch",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDispatch_CompanyId_DocumentAppId",
                schema: "kernel",
                table: "DocumentDispatch",
                columns: new[] { "CompanyId", "DocumentAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDispatch_CompanyId_MailDeliveryAppId",
                schema: "kernel",
                table: "DocumentDispatch",
                columns: new[] { "CompanyId", "MailDeliveryAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentShare_AppId",
                schema: "kernel",
                table: "DocumentShare",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentShare_CompanyId",
                schema: "kernel",
                table: "DocumentShare",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentShare_CompanyId_DocumentAppId",
                schema: "kernel",
                table: "DocumentShare",
                columns: new[] { "CompanyId", "DocumentAppId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentShare_Token",
                schema: "kernel",
                table: "DocumentShare",
                column: "Token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentDispatch",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "DocumentShare",
                schema: "kernel");
        }
    }
}

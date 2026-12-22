using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Mail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MailDelivery",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    TemplateKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    RecordType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    RecordId = table.Column<Guid>(type: "uuid", nullable: true),
                    To = table.Column<string>(type: "text", nullable: false),
                    Cc = table.Column<string>(type: "text", nullable: true),
                    Bcc = table.Column<string>(type: "text", nullable: true),
                    Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Way = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DedupKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AttachmentNames = table.Column<string>(type: "text", nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MailDelivery", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MailTemplate",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Body = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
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
                    table.PrimaryKey("PK_MailTemplate", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MailContent",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    MailDeliveryId = table.Column<long>(type: "bigint", nullable: false),
                    Mime = table.Column<byte[]>(type: "bytea", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MailContent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MailContent_MailDelivery_MailDeliveryId",
                        column: x => x.MailDeliveryId,
                        principalSchema: "kernel",
                        principalTable: "MailDelivery",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MailContent_AppId",
                schema: "kernel",
                table: "MailContent",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MailContent_CompanyId",
                schema: "kernel",
                table: "MailContent",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_MailContent_MailDeliveryId",
                schema: "kernel",
                table: "MailContent",
                column: "MailDeliveryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MailDelivery_AppId",
                schema: "kernel",
                table: "MailDelivery",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MailDelivery_CompanyId",
                schema: "kernel",
                table: "MailDelivery",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_MailDelivery_CompanyId_DedupKey",
                schema: "kernel",
                table: "MailDelivery",
                columns: new[] { "CompanyId", "DedupKey" },
                unique: true,
                filter: "\"DedupKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MailDelivery_CompanyId_RecordType_RecordId",
                schema: "kernel",
                table: "MailDelivery",
                columns: new[] { "CompanyId", "RecordType", "RecordId" });

            migrationBuilder.CreateIndex(
                name: "IX_MailDelivery_State_NextAttemptAt",
                schema: "kernel",
                table: "MailDelivery",
                columns: new[] { "State", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MailTemplate_AppId",
                schema: "kernel",
                table: "MailTemplate",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MailTemplate_CompanyId",
                schema: "kernel",
                table: "MailTemplate",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_MailTemplate_CompanyId_Key_Language",
                schema: "kernel",
                table: "MailTemplate",
                columns: new[] { "CompanyId", "Key", "Language" },
                unique: true,
                filter: "\"UpdateState\" <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MailContent",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "MailTemplate",
                schema: "kernel");

            migrationBuilder.DropTable(
                name: "MailDelivery",
                schema: "kernel");
        }
    }
}

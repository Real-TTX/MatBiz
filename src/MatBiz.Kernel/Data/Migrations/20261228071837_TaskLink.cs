using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class TaskLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TaskLink",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TodoId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    RemoteTaskId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    MayExist = table.Column<bool>(type: "boolean", nullable: false),
                    IsDoneThere = table.Column<bool>(type: "boolean", nullable: false),
                    CompleteTriedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PendingAction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttempt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LeaseUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ErrorDetail = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    SentTitle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SentLink = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SentDueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SentPriority = table.Column<int>(type: "integer", nullable: false),
                    SentProjectId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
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
                    table.PrimaryKey("PK_TaskLink", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaskLink_AppId",
                schema: "kernel",
                table: "TaskLink",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TaskLink_CompanyId",
                schema: "kernel",
                table: "TaskLink",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_TaskLink_CompanyId_Status_NextAttempt",
                schema: "kernel",
                table: "TaskLink",
                columns: new[] { "CompanyId", "Status", "NextAttempt" });

            migrationBuilder.CreateIndex(
                name: "IX_TaskLink_CompanyId_TodoId",
                schema: "kernel",
                table: "TaskLink",
                columns: new[] { "CompanyId", "TodoId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaskLink",
                schema: "kernel");
        }
    }
}

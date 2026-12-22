using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class ModuleState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ModuleState",
                schema: "kernel",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ModuleId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    EnabledDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DisabledDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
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
                    table.PrimaryKey("PK_ModuleState", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ModuleState_AppId",
                schema: "kernel",
                table: "ModuleState",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModuleState_CompanyId",
                schema: "kernel",
                table: "ModuleState",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ModuleState_CompanyId_ModuleId",
                schema: "kernel",
                table: "ModuleState",
                columns: new[] { "CompanyId", "ModuleId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ModuleState",
                schema: "kernel");
        }
    }
}

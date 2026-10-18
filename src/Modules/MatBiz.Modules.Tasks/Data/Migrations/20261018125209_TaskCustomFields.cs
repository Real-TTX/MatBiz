using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Tasks.Data.Migrations
{
    /// <inheritdoc />
    public partial class TaskCustomFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomValues",
                schema: "tasks",
                table: "TaskItem",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomValues",
                schema: "tasks",
                table: "TaskItem");
        }
    }
}

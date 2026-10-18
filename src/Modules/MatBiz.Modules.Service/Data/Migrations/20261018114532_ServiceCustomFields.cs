using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Service.Data.Migrations
{
    /// <inheritdoc />
    public partial class ServiceCustomFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomValues",
                schema: "service",
                table: "Ticket",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomValues",
                schema: "service",
                table: "Equipment",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomValues",
                schema: "service",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "CustomValues",
                schema: "service",
                table: "Equipment");
        }
    }
}

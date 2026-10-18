using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Sales.Data.Migrations
{
    /// <inheritdoc />
    public partial class PricesAndGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Prices",
                schema: "sales",
                table: "ProductRef",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Group",
                schema: "sales",
                table: "CustomerRef",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Prices",
                schema: "sales",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "Group",
                schema: "sales",
                table: "CustomerRef");
        }
    }
}

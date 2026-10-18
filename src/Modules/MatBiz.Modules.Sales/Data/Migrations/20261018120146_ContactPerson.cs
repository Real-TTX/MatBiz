using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Sales.Data.Migrations
{
    /// <inheritdoc />
    public partial class ContactPerson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContactEmail",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactName",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Contacts",
                schema: "sales",
                table: "CustomerRef",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContactEmail",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "ContactName",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "Contacts",
                schema: "sales",
                table: "CustomerRef");
        }
    }
}

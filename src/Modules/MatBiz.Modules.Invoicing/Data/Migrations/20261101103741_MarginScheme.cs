using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Invoicing.Data.Migrations
{
    /// <inheritdoc />
    public partial class MarginScheme : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MarginScheme",
                schema: "invoicing",
                table: "ProductRef",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MarginScheme",
                schema: "invoicing",
                table: "InvoiceLine",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MarginScheme",
                schema: "invoicing",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "MarginScheme",
                schema: "invoicing",
                table: "InvoiceLine");
        }
    }
}

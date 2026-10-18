using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Invoicing.Data.Migrations
{
    /// <inheritdoc />
    public partial class BillingAddress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AddressAddition",
                schema: "invoicing",
                table: "Invoice",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Addresses",
                schema: "invoicing",
                table: "CustomerRef",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AddressAddition",
                schema: "invoicing",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "Addresses",
                schema: "invoicing",
                table: "CustomerRef");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Sales.Data.Migrations
{
    /// <inheritdoc />
    public partial class ShippingAndAddresses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AddressAddition",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingCity",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingCountry",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingName",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingPostalCode",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingStreet",
                schema: "sales",
                table: "SalesDocument",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Addresses",
                schema: "sales",
                table: "CustomerRef",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AddressAddition",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "ShippingCity",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "ShippingCountry",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "ShippingName",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "ShippingPostalCode",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "ShippingStreet",
                schema: "sales",
                table: "SalesDocument");

            migrationBuilder.DropColumn(
                name: "Addresses",
                schema: "sales",
                table: "CustomerRef");
        }
    }
}

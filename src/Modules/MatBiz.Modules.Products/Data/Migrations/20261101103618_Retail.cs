using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Products.Data.Migrations
{
    /// <inheritdoc />
    public partial class Retail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Condition",
                schema: "products",
                table: "Product",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConditionNote",
                schema: "products",
                table: "Product",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsUnique",
                schema: "products",
                table: "Product",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MarginScheme",
                schema: "products",
                table: "Product",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SerialNumber",
                schema: "products",
                table: "Product",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_TenantId_SerialNumber",
                schema: "products",
                table: "Product",
                columns: new[] { "TenantId", "SerialNumber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Product_TenantId_SerialNumber",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "Condition",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "ConditionNote",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "IsUnique",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "MarginScheme",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "SerialNumber",
                schema: "products",
                table: "Product");
        }
    }
}

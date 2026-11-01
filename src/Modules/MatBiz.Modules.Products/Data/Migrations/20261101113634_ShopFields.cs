using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Products.Data.Migrations
{
    /// <inheritdoc />
    public partial class ShopFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CompareAtPrice",
                schema: "products",
                table: "Product",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Handle",
                schema: "products",
                table: "Product",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoDescription",
                schema: "products",
                table: "Product",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoTitle",
                schema: "products",
                table: "Product",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_TenantId_Handle",
                schema: "products",
                table: "Product",
                columns: new[] { "TenantId", "Handle" },
                unique: true,
                filter: "\"UpdateState\" <> 0 AND \"Handle\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Product_TenantId_Handle",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "CompareAtPrice",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "Handle",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "SeoDescription",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "SeoTitle",
                schema: "products",
                table: "Product");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Products.Data.Migrations
{
    /// <inheritdoc />
    public partial class CustomText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomText",
                schema: "products",
                table: "Product",
                type: "text",
                nullable: true,
                computedColumnSql: "\"CustomValues\"::text",
                stored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomText",
                schema: "products",
                table: "Product");
        }
    }
}

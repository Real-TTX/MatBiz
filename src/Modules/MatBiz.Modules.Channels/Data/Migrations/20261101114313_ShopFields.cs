using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Channels.Data.Migrations
{
    /// <inheritdoc />
    public partial class ShopFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CompareAtPrice",
                schema: "channels",
                table: "ProductRef",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Handle",
                schema: "channels",
                table: "ProductRef",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoDescription",
                schema: "channels",
                table: "ProductRef",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoTitle",
                schema: "channels",
                table: "ProductRef",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompareAtPrice",
                schema: "channels",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "Handle",
                schema: "channels",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "SeoDescription",
                schema: "channels",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "SeoTitle",
                schema: "channels",
                table: "ProductRef");
        }
    }
}

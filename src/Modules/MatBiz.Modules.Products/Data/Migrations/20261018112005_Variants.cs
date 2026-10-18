using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Products.Data.Migrations
{
    /// <inheritdoc />
    public partial class Variants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ParentId",
                schema: "products",
                table: "Product",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VariantOptions",
                schema: "products",
                table: "Product",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VariantValues",
                schema: "products",
                table: "Product",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_ParentId",
                schema: "products",
                table: "Product",
                column: "ParentId");

            migrationBuilder.AddForeignKey(
                name: "FK_Product_Product_ParentId",
                schema: "products",
                table: "Product",
                column: "ParentId",
                principalSchema: "products",
                principalTable: "Product",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Product_Product_ParentId",
                schema: "products",
                table: "Product");

            migrationBuilder.DropIndex(
                name: "IX_Product_ParentId",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "ParentId",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "VariantOptions",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "VariantValues",
                schema: "products",
                table: "Product");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Channels.Data.Migrations
{
    /// <inheritdoc />
    public partial class Variants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ParentId",
                schema: "channels",
                table: "ProductRef",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VariantOptions",
                schema: "channels",
                table: "ProductRef",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VariantValues",
                schema: "channels",
                table: "ProductRef",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductRef_TenantId_ParentId",
                schema: "channels",
                table: "ProductRef",
                columns: new[] { "TenantId", "ParentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductRef_TenantId_ParentId",
                schema: "channels",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "ParentId",
                schema: "channels",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "VariantOptions",
                schema: "channels",
                table: "ProductRef");

            migrationBuilder.DropColumn(
                name: "VariantValues",
                schema: "channels",
                table: "ProductRef");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Suppliers.Data.Migrations
{
    /// <inheritdoc />
    public partial class SupplierCustomText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomText",
                schema: "suppliers",
                table: "Supplier",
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
                schema: "suppliers",
                table: "Supplier");
        }
    }
}

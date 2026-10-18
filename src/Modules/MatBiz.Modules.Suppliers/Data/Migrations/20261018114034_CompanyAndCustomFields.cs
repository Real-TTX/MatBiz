using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Suppliers.Data.Migrations
{
    /// <inheritdoc />
    public partial class CompanyAndCustomFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CompanyId",
                schema: "suppliers",
                table: "Supplier",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompanyName",
                schema: "suppliers",
                table: "Supplier",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomValues",
                schema: "suppliers",
                table: "Supplier",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "suppliers",
                table: "Supplier");

            migrationBuilder.DropColumn(
                name: "CompanyName",
                schema: "suppliers",
                table: "Supplier");

            migrationBuilder.DropColumn(
                name: "CustomValues",
                schema: "suppliers",
                table: "Supplier");
        }
    }
}

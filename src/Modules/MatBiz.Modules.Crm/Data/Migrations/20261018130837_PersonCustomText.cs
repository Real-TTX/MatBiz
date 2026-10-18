using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Crm.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonCustomText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomText",
                schema: "crm",
                table: "Person",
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
                schema: "crm",
                table: "Person");
        }
    }
}

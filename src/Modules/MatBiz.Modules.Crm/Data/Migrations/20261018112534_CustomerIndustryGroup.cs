using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Crm.Data.Migrations
{
    /// <inheritdoc />
    public partial class CustomerIndustryGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Group",
                schema: "crm",
                table: "Customer",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Industry",
                schema: "crm",
                table: "Customer",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Group",
                schema: "crm",
                table: "Customer");

            migrationBuilder.DropColumn(
                name: "Industry",
                schema: "crm",
                table: "Customer");
        }
    }
}

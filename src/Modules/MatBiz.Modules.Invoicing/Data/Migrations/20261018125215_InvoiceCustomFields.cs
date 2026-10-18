using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Modules.Invoicing.Data.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceCustomFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomValues",
                schema: "invoicing",
                table: "Invoice",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomValues",
                schema: "invoicing",
                table: "Invoice");
        }
    }
}

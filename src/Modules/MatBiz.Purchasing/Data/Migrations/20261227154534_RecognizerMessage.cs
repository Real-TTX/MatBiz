using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Purchasing.Data.Migrations
{
    /// <inheritdoc />
    internal partial class RecognizerMessage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RecognizerMessage",
                schema: "purchasing",
                table: "InvoiceImport",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RecognizerMessage",
                schema: "purchasing",
                table: "InvoiceImport");
        }
    }
}

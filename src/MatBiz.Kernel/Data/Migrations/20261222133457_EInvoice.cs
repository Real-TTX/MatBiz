using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class EInvoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BuyerReference",
                schema: "kernel",
                table: "Document",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EInvoiceFormat",
                schema: "kernel",
                table: "Document",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "None");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BuyerReference",
                schema: "kernel",
                table: "Document");

            migrationBuilder.DropColumn(
                name: "EInvoiceFormat",
                schema: "kernel",
                table: "Document");
        }
    }
}

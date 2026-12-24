using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class ReceivedDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "StatedAmount",
                schema: "kernel",
                table: "DocumentLine",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PartnerNumber",
                schema: "kernel",
                table: "Document",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Stated",
                schema: "kernel",
                table: "Document",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StatedAmount",
                schema: "kernel",
                table: "DocumentLine");

            migrationBuilder.DropColumn(
                name: "PartnerNumber",
                schema: "kernel",
                table: "Document");

            migrationBuilder.DropColumn(
                name: "Stated",
                schema: "kernel",
                table: "Document");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class DocumentNumberAndNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "NumberCounter",
                schema: "kernel",
                table: "Document",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumberPeriod",
                schema: "kernel",
                table: "Document",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxNotes",
                schema: "kernel",
                table: "Document",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NumberCounter",
                schema: "kernel",
                table: "Document");

            migrationBuilder.DropColumn(
                name: "NumberPeriod",
                schema: "kernel",
                table: "Document");

            migrationBuilder.DropColumn(
                name: "TaxNotes",
                schema: "kernel",
                table: "Document");
        }
    }
}

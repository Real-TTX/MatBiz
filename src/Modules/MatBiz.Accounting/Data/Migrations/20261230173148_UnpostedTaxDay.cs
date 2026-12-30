using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Accounting.Data.Migrations
{
    /// <inheritdoc />
    internal partial class UnpostedTaxDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "TaxDay",
                schema: "accounting",
                table: "Unposted",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TaxDay",
                schema: "accounting",
                table: "Unposted");
        }
    }
}

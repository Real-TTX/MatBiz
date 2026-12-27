using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Payments.Data.Migrations
{
    /// <inheritdoc />
    internal partial class PaidOn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "PaidOn",
                schema: "payments",
                table: "Payment",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PaidOn",
                schema: "payments",
                table: "Payment");
        }
    }
}

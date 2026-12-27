using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Service.Data.Migrations
{
    /// <inheritdoc />
    internal partial class ServiceDoneBefore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DoneBefore",
                schema: "service",
                table: "ServiceOrder",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DoneBefore",
                schema: "service",
                table: "ServiceOrder");
        }
    }
}

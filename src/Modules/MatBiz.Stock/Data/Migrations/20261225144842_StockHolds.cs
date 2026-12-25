using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Stock.Data.Migrations
{
    /// <inheritdoc />
    internal partial class StockHolds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReferenceType",
                schema: "stock",
                table: "StockReservation",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "sales.order");

            migrationBuilder.AddColumn<Guid>(
                name: "ReversalOf",
                schema: "stock",
                table: "StockBooking",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReferenceType",
                schema: "stock",
                table: "StockReservation");

            migrationBuilder.DropColumn(
                name: "ReversalOf",
                schema: "stock",
                table: "StockBooking");
        }
    }
}

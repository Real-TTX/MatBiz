using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Purchasing.Data.Migrations
{
    /// <inheritdoc />
    internal partial class LatePaperAndPaidOn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "BookedDate",
                schema: "purchasing",
                table: "SupplierInvoice",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PaidOn",
                schema: "purchasing",
                table: "InvoicePayment",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BookedDate",
                schema: "purchasing",
                table: "SupplierInvoice");

            migrationBuilder.DropColumn(
                name: "PaidOn",
                schema: "purchasing",
                table: "InvoicePayment");
        }
    }
}

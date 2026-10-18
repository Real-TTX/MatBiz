using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Modules.Products.Data.Migrations
{
    /// <inheritdoc />
    public partial class ImagesTreeAndDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductCategory_TenantId_Name",
                schema: "products",
                table: "ProductCategory");

            migrationBuilder.AddColumn<string>(
                name: "ImageKey",
                schema: "products",
                table: "ProductCategory",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageType",
                schema: "products",
                table: "ProductCategory",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ParentId",
                schema: "products",
                table: "ProductCategory",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CountryOfOrigin",
                schema: "products",
                table: "Product",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomValues",
                schema: "products",
                table: "Product",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomsTariff",
                schema: "products",
                table: "Product",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "HeightCm",
                schema: "products",
                table: "Product",
                type: "numeric(10,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LengthCm",
                schema: "products",
                table: "Product",
                type: "numeric(10,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Manufacturer",
                schema: "products",
                table: "Product",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManufacturerNumber",
                schema: "products",
                table: "Product",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PackagingUnit",
                schema: "products",
                table: "Product",
                type: "numeric(12,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShortDescription",
                schema: "products",
                table: "Product",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WidthCm",
                schema: "products",
                table: "Product",
                type: "numeric(10,2)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProductImage",
                schema: "products",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProductId = table.Column<long>(type: "bigint", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    AltText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsMain = table.Column<bool>(type: "boolean", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductImage", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductImage_Product_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "products",
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductCategory_ParentId",
                schema: "products",
                table: "ProductCategory",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductCategory_TenantId_ParentId_Name",
                schema: "products",
                table: "ProductCategory",
                columns: new[] { "TenantId", "ParentId", "Name" },
                unique: true,
                filter: "\"UpdateState\" <> 0")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_ProductImage_ProductId",
                schema: "products",
                table: "ProductImage",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductImage_TenantId",
                schema: "products",
                table: "ProductImage",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductImage_TenantId_ProductId",
                schema: "products",
                table: "ProductImage",
                columns: new[] { "TenantId", "ProductId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ProductCategory_ProductCategory_ParentId",
                schema: "products",
                table: "ProductCategory",
                column: "ParentId",
                principalSchema: "products",
                principalTable: "ProductCategory",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductCategory_ProductCategory_ParentId",
                schema: "products",
                table: "ProductCategory");

            migrationBuilder.DropTable(
                name: "ProductImage",
                schema: "products");

            migrationBuilder.DropIndex(
                name: "IX_ProductCategory_ParentId",
                schema: "products",
                table: "ProductCategory");

            migrationBuilder.DropIndex(
                name: "IX_ProductCategory_TenantId_ParentId_Name",
                schema: "products",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "ImageKey",
                schema: "products",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "ImageType",
                schema: "products",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "ParentId",
                schema: "products",
                table: "ProductCategory");

            migrationBuilder.DropColumn(
                name: "CountryOfOrigin",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "CustomValues",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "CustomsTariff",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "HeightCm",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "LengthCm",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "Manufacturer",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "ManufacturerNumber",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "PackagingUnit",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "ShortDescription",
                schema: "products",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "WidthCm",
                schema: "products",
                table: "Product");

            migrationBuilder.CreateIndex(
                name: "IX_ProductCategory_TenantId_Name",
                schema: "products",
                table: "ProductCategory",
                columns: new[] { "TenantId", "Name" },
                unique: true,
                filter: "\"UpdateState\" <> 0");
        }
    }
}

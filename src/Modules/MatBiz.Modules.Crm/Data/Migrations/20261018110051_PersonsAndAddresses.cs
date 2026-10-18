using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Modules.Crm.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonsAndAddresses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ParentId",
                schema: "crm",
                table: "Customer",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Department",
                schema: "crm",
                table: "Contact",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PersonId",
                schema: "crm",
                table: "Contact",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CustomerAddress",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CustomerId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PostalCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerAddress", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerAddress_Customer_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "crm",
                        principalTable: "Customer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Person",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Salutation = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Title = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    FirstName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Mobile = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    BirthDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Remarks = table.Column<string>(type: "text", nullable: true),
                    CustomValues = table.Column<string>(type: "jsonb", nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    TenantId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Person", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Customer_ParentId",
                schema: "crm",
                table: "Customer",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_Contact_PersonId",
                schema: "crm",
                table: "Contact",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerAddress_CustomerId",
                schema: "crm",
                table: "CustomerAddress",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerAddress_TenantId",
                schema: "crm",
                table: "CustomerAddress",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Person_TenantId",
                schema: "crm",
                table: "Person",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Person_TenantId_LastName_FirstName",
                schema: "crm",
                table: "Person",
                columns: new[] { "TenantId", "LastName", "FirstName" });

            migrationBuilder.AddForeignKey(
                name: "FK_Contact_Person_PersonId",
                schema: "crm",
                table: "Contact",
                column: "PersonId",
                principalSchema: "crm",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Customer_Customer_ParentId",
                schema: "crm",
                table: "Customer",
                column: "ParentId",
                principalSchema: "crm",
                principalTable: "Customer",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Every contact so far becomes a person of its own, linked to its customer (the names stay on the link as copies).
            migrationBuilder.Sql("""
                ALTER TABLE crm."Person" ADD COLUMN "LegacyContactId" bigint;
                INSERT INTO crm."Person" ("FirstName", "LastName", "Email", "Phone", "CreateDate", "CreateUserId", "UpdateDate", "UpdateUserId", "TenantId", "UpdateState", "LegacyContactId")
                SELECT left("FirstName", 100), left("LastName", 100), left("Email", 200), left("Phone", 60), "CreateDate", "CreateUserId", "UpdateDate", "UpdateUserId", "TenantId",
                       "UpdateState", "Id"
                FROM crm."Contact";
                UPDATE crm."Contact" c SET "PersonId" = p."Id" FROM crm."Person" p WHERE p."LegacyContactId" = c."Id";
                ALTER TABLE crm."Person" DROP COLUMN "LegacyContactId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Contact_Person_PersonId",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropForeignKey(
                name: "FK_Customer_Customer_ParentId",
                schema: "crm",
                table: "Customer");

            migrationBuilder.DropTable(
                name: "CustomerAddress",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "Person",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_Customer_ParentId",
                schema: "crm",
                table: "Customer");

            migrationBuilder.DropIndex(
                name: "IX_Contact_PersonId",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropColumn(
                name: "ParentId",
                schema: "crm",
                table: "Customer");

            migrationBuilder.DropColumn(
                name: "Department",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropColumn(
                name: "PersonId",
                schema: "crm",
                table: "Contact");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Host.Data.Migrations
{
    /// <inheritdoc />
    internal partial class IdentitySignIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IdToken",
                schema: "host",
                table: "AccountSession",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdentitySessionId",
                schema: "host",
                table: "AccountSession",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "IdentityLinkedAt",
                schema: "host",
                table: "Account",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdentitySubject",
                schema: "host",
                table: "Account",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountSession_IdentitySessionId",
                schema: "host",
                table: "AccountSession",
                column: "IdentitySessionId");

            migrationBuilder.CreateIndex(
                name: "IX_Account_IdentitySubject",
                schema: "host",
                table: "Account",
                column: "IdentitySubject",
                unique: true,
                filter: "\"IdentitySubject\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AccountSession_IdentitySessionId",
                schema: "host",
                table: "AccountSession");

            migrationBuilder.DropIndex(
                name: "IX_Account_IdentitySubject",
                schema: "host",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "IdToken",
                schema: "host",
                table: "AccountSession");

            migrationBuilder.DropColumn(
                name: "IdentitySessionId",
                schema: "host",
                table: "AccountSession");

            migrationBuilder.DropColumn(
                name: "IdentityLinkedAt",
                schema: "host",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "IdentitySubject",
                schema: "host",
                table: "Account");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBiz.Kernel.Data.Migrations
{
    /// <inheritdoc />
    internal partial class AutomationQueues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "SubscriptionId",
                schema: "kernel",
                table: "WebhookDelivery",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                schema: "kernel",
                table: "WebhookDelivery",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Origin",
                schema: "kernel",
                table: "WebhookDelivery",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecretProtected",
                schema: "kernel",
                table: "WebhookDelivery",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Url",
                schema: "kernel",
                table: "WebhookDelivery",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CorrelationId",
                schema: "kernel",
                table: "MailDelivery",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDelivery_CompanyId_IdempotencyKey",
                schema: "kernel",
                table: "WebhookDelivery",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WebhookDelivery_CompanyId_IdempotencyKey",
                schema: "kernel",
                table: "WebhookDelivery");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                schema: "kernel",
                table: "WebhookDelivery");

            migrationBuilder.DropColumn(
                name: "Origin",
                schema: "kernel",
                table: "WebhookDelivery");

            migrationBuilder.DropColumn(
                name: "SecretProtected",
                schema: "kernel",
                table: "WebhookDelivery");

            migrationBuilder.DropColumn(
                name: "Url",
                schema: "kernel",
                table: "WebhookDelivery");

            migrationBuilder.DropColumn(
                name: "CorrelationId",
                schema: "kernel",
                table: "MailDelivery");

            migrationBuilder.AlterColumn<long>(
                name: "SubscriptionId",
                schema: "kernel",
                table: "WebhookDelivery",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}

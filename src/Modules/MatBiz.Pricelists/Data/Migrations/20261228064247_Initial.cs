using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBiz.Pricelists.Data.Migrations
{
    /// <inheritdoc />
    internal partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "pricelists");

            migrationBuilder.CreateTable(
                name: "Bin",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    LocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bin", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CreditAccount",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContactId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreditLimit = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    IsUnlimited = table.Column<bool>(type: "boolean", nullable: false),
                    IsBlocked = table.Column<bool>(type: "boolean", nullable: false),
                    BlockReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditAccount", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CreditException",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DocumentAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContactId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreditLimit = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    Used = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    IsBlocked = table.Column<bool>(type: "boolean", nullable: false),
                    Overridden = table.Column<bool>(type: "boolean", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditException", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessage",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    CorrelationId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    OccurredDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProcessedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessage", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PriceList",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PriceMode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric(5,2)", nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceList", x => x.Id);
                    table.CheckConstraint("CK_PriceList_Period", "\"ValidTo\" IS NULL OR \"ValidFrom\" IS NULL OR \"ValidTo\" >= \"ValidFrom\"");
                });

            migrationBuilder.CreateTable(
                name: "ItemBin",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    LocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    BinId = table.Column<long>(type: "bigint", nullable: false),
                    BinCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemBin", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemBin_Bin_BinId",
                        column: x => x.BinId,
                        principalSchema: "pricelists",
                        principalTable: "Bin",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PriceListAssignment",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PriceListId = table.Column<long>(type: "bigint", nullable: false),
                    ListAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContactId = table.Column<Guid>(type: "uuid", nullable: true),
                    PriceGroup = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Rank = table.Column<int>(type: "integer", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceListAssignment", x => x.Id);
                    table.CheckConstraint("CK_PriceListAssignment_One", "(\"ContactId\" IS NULL) <> (\"PriceGroup\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_PriceListAssignment_PriceList_PriceListId",
                        column: x => x.PriceListId,
                        principalSchema: "pricelists",
                        principalTable: "PriceList",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PriceListLine",
                schema: "pricelists",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PriceListId = table.Column<long>(type: "bigint", nullable: false),
                    ListAppId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    MinQuantity = table.Column<decimal>(type: "numeric(14,3)", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateState = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceListLine", x => x.Id);
                    table.CheckConstraint("CK_PriceListLine_Values", "\"MinQuantity\" > 0 AND \"Price\" >= 0");
                    table.ForeignKey(
                        name: "FK_PriceListLine_PriceList_PriceListId",
                        column: x => x.PriceListId,
                        principalSchema: "pricelists",
                        principalTable: "PriceList",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bin_AppId",
                schema: "pricelists",
                table: "Bin",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Bin_CompanyId",
                schema: "pricelists",
                table: "Bin",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Bin_CompanyId_LocationId_Code",
                schema: "pricelists",
                table: "Bin",
                columns: new[] { "CompanyId", "LocationId", "Code" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_CreditAccount_AppId",
                schema: "pricelists",
                table: "CreditAccount",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditAccount_CompanyId",
                schema: "pricelists",
                table: "CreditAccount",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditAccount_CompanyId_ContactId",
                schema: "pricelists",
                table: "CreditAccount",
                columns: new[] { "CompanyId", "ContactId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_CreditException_AppId",
                schema: "pricelists",
                table: "CreditException",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditException_CompanyId",
                schema: "pricelists",
                table: "CreditException",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditException_CompanyId_DocumentAppId",
                schema: "pricelists",
                table: "CreditException",
                columns: new[] { "CompanyId", "DocumentAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemBin_AppId",
                schema: "pricelists",
                table: "ItemBin",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemBin_BinId",
                schema: "pricelists",
                table: "ItemBin",
                column: "BinId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBin_CompanyId",
                schema: "pricelists",
                table: "ItemBin",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBin_CompanyId_ItemId_LocationId",
                schema: "pricelists",
                table: "ItemBin",
                columns: new[] { "CompanyId", "ItemId", "LocationId" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_EventId",
                schema: "pricelists",
                table: "OutboxMessage",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_ProcessedDate_NextAttemptDate",
                schema: "pricelists",
                table: "OutboxMessage",
                columns: new[] { "ProcessedDate", "NextAttemptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceList_AppId",
                schema: "pricelists",
                table: "PriceList",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PriceList_CompanyId",
                schema: "pricelists",
                table: "PriceList",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceList_CompanyId_Code",
                schema: "pricelists",
                table: "PriceList",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "\"UpdateState\" <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_PriceListAssignment_AppId",
                schema: "pricelists",
                table: "PriceListAssignment",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PriceListAssignment_CompanyId",
                schema: "pricelists",
                table: "PriceListAssignment",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceListAssignment_CompanyId_ContactId",
                schema: "pricelists",
                table: "PriceListAssignment",
                columns: new[] { "CompanyId", "ContactId" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceListAssignment_CompanyId_PriceGroup",
                schema: "pricelists",
                table: "PriceListAssignment",
                columns: new[] { "CompanyId", "PriceGroup" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceListAssignment_PriceListId_ContactId",
                schema: "pricelists",
                table: "PriceListAssignment",
                columns: new[] { "PriceListId", "ContactId" },
                unique: true,
                filter: "\"UpdateState\" <> 0 AND \"ContactId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PriceListAssignment_PriceListId_PriceGroup",
                schema: "pricelists",
                table: "PriceListAssignment",
                columns: new[] { "PriceListId", "PriceGroup" },
                unique: true,
                filter: "\"UpdateState\" <> 0 AND \"PriceGroup\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PriceListLine_AppId",
                schema: "pricelists",
                table: "PriceListLine",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PriceListLine_CompanyId",
                schema: "pricelists",
                table: "PriceListLine",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceListLine_CompanyId_ItemId",
                schema: "pricelists",
                table: "PriceListLine",
                columns: new[] { "CompanyId", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceListLine_PriceListId_ItemId_MinQuantity",
                schema: "pricelists",
                table: "PriceListLine",
                columns: new[] { "PriceListId", "ItemId", "MinQuantity" },
                unique: true,
                filter: "\"UpdateState\" <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CreditAccount",
                schema: "pricelists");

            migrationBuilder.DropTable(
                name: "CreditException",
                schema: "pricelists");

            migrationBuilder.DropTable(
                name: "ItemBin",
                schema: "pricelists");

            migrationBuilder.DropTable(
                name: "OutboxMessage",
                schema: "pricelists");

            migrationBuilder.DropTable(
                name: "PriceListAssignment",
                schema: "pricelists");

            migrationBuilder.DropTable(
                name: "PriceListLine",
                schema: "pricelists");

            migrationBuilder.DropTable(
                name: "Bin",
                schema: "pricelists");

            migrationBuilder.DropTable(
                name: "PriceList",
                schema: "pricelists");
        }
    }
}

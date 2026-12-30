using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoreLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CoreSessionId",
                table: "UserTokenEntities",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FromCore",
                table: "UserRoleEntities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CoreStatus",
                table: "UserEntities",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CoreUserId",
                table: "UserEntities",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CoreSentAt",
                table: "NotificationEntities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomData",
                table: "EmployeeEntities",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CoreDecisionEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreDecisionEntities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CoreLoginEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StateHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BrowserHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Nonce = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CodeVerifier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ReturnUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TicketHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TicketExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CoreSessionId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreLoginEntities", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserEntities_CoreUserId",
                table: "UserEntities",
                column: "CoreUserId",
                unique: true,
                filter: "\"IsDeleted\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_CoreDecisionEntities_UserId_Key",
                table: "CoreDecisionEntities",
                columns: new[] { "UserId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreLoginEntities_ExpiresAt",
                table: "CoreLoginEntities",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_CoreLoginEntities_StateHash",
                table: "CoreLoginEntities",
                column: "StateHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreLoginEntities_TicketHash",
                table: "CoreLoginEntities",
                column: "TicketHash");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoreDecisionEntities");

            migrationBuilder.DropTable(
                name: "CoreLoginEntities");

            migrationBuilder.DropIndex(
                name: "IX_UserEntities_CoreUserId",
                table: "UserEntities");

            migrationBuilder.DropColumn(
                name: "CoreSessionId",
                table: "UserTokenEntities");

            migrationBuilder.DropColumn(
                name: "FromCore",
                table: "UserRoleEntities");

            migrationBuilder.DropColumn(
                name: "CoreStatus",
                table: "UserEntities");

            migrationBuilder.DropColumn(
                name: "CoreUserId",
                table: "UserEntities");

            migrationBuilder.DropColumn(
                name: "CoreSentAt",
                table: "NotificationEntities");

            migrationBuilder.DropColumn(
                name: "CustomData",
                table: "EmployeeEntities");
        }
    }
}

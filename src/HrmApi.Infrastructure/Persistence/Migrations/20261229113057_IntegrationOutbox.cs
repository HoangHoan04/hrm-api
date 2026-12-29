using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmApi.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hàng đợi gửi tin (email, SMS, Zalo, đẩy, webhook), thêm cột cho cấu hình SMS, Zalo và mẫu thông báo.
    /// Snapshot lần này gồm thêm UserEntities, UserTokenEntities: hai bảng đó đã được tạo bằng SQL ở RestoreUserAuthTables nên không tạo lại ở đây.
    /// </summary>
    public partial class IntegrationOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NotificationTemplateEntities_Code",
                table: "NotificationTemplateEntities");

            migrationBuilder.AlterColumn<string>(
                name: "SecretKey",
                table: "ZaloOaConfigEntities",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "RefreshToken",
                table: "ZaloOaConfigEntities",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(2000)",
                oldMaxLength: 2000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AccessToken",
                table: "ZaloOaConfigEntities",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(2000)",
                oldMaxLength: 2000,
                oldNullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AccessTokenExpiresAt",
                table: "ZaloOaConfigEntities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Secret",
                table: "WebhookSubscriptionEntities",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ApiKey",
                table: "SmsGatewayConfigEntities",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<string>(
                name: "SecretKey",
                table: "SmsGatewayConfigEntities",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalTemplateId",
                table: "NotificationTemplateEntities",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OutboxMessageEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Recipient = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Body = table.Column<string>(type: "text", nullable: false),
                    EventType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    WebhookSubscriptionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExternalTemplateId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessageEntities", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationTemplateEntities_Code_Channel",
                table: "NotificationTemplateEntities",
                columns: new[] { "Code", "Channel" },
                unique: true,
                filter: "\"IsDeleted\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessageEntities_Status_NextAttemptAt",
                table: "OutboxMessageEntities",
                columns: new[] { "Status", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessageEntities_WebhookSubscriptionId",
                table: "OutboxMessageEntities",
                column: "WebhookSubscriptionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutboxMessageEntities");

            migrationBuilder.DropIndex(
                name: "IX_NotificationTemplateEntities_Code_Channel",
                table: "NotificationTemplateEntities");

            migrationBuilder.DropColumn(
                name: "AccessTokenExpiresAt",
                table: "ZaloOaConfigEntities");

            migrationBuilder.DropColumn(
                name: "SecretKey",
                table: "SmsGatewayConfigEntities");

            migrationBuilder.DropColumn(
                name: "ExternalTemplateId",
                table: "NotificationTemplateEntities");

            migrationBuilder.AlterColumn<string>(
                name: "SecretKey",
                table: "ZaloOaConfigEntities",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000);

            migrationBuilder.AlterColumn<string>(
                name: "RefreshToken",
                table: "ZaloOaConfigEntities",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(4000)",
                oldMaxLength: 4000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AccessToken",
                table: "ZaloOaConfigEntities",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(4000)",
                oldMaxLength: 4000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Secret",
                table: "WebhookSubscriptionEntities",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ApiKey",
                table: "SmsGatewayConfigEntities",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationTemplateEntities_Code",
                table: "NotificationTemplateEntities",
                column: "Code",
                unique: true,
                filter: "\"IsDeleted\" = FALSE");
        }
    }
}

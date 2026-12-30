using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EContractAndProcess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TemplateContent",
                table: "ContractTypeEntities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ESignMessage",
                table: "ContractEntities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ESignRef",
                table: "ContractEntities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ESignSentAt",
                table: "ContractEntities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ESignStatus",
                table: "ContractEntities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ESignUrl",
                table: "ContractEntities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NationalId",
                table: "ContractEntities",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EContractConfigEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    ApiUrl = table.Column<string>(type: "text", nullable: false),
                    ApiKey = table.Column<string>(type: "text", nullable: false),
                    WebhookSecret = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EContractConfigEntities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeProcessEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    AnchorDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeProcessEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmployeeProcessEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProcessTemplateEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    PositionMasterId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessTemplateEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProcessTemplateEntities_PositionMasterEntities_PositionMast~",
                        column: x => x.PositionMasterId,
                        principalTable: "PositionMasterEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeProcessTaskEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProcessId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Assignee = table.Column<string>(type: "text", nullable: false),
                    AssigneeEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    DoneAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DoneByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: true),
                    RemindedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeProcessTaskEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmployeeProcessTaskEntities_EmployeeEntities_AssigneeEmploy~",
                        column: x => x.AssigneeEmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EmployeeProcessTaskEntities_EmployeeProcessEntities_Process~",
                        column: x => x.ProcessId,
                        principalTable: "EmployeeProcessEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProcessTemplateItemEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Assignee = table.Column<string>(type: "text", nullable: false),
                    AssigneeEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                    DueOffsetDays = table.Column<int>(type: "integer", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessTemplateItemEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProcessTemplateItemEntities_ProcessTemplateEntities_Templat~",
                        column: x => x.TemplateId,
                        principalTable: "ProcessTemplateEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractEntities_ESignRef",
                table: "ContractEntities",
                column: "ESignRef");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeProcessEntities_EmployeeId_Kind_AnchorDate",
                table: "EmployeeProcessEntities",
                columns: new[] { "EmployeeId", "Kind", "AnchorDate" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeProcessTaskEntities_AssigneeEmployeeId",
                table: "EmployeeProcessTaskEntities",
                column: "AssigneeEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeProcessTaskEntities_DoneAt_DueDate",
                table: "EmployeeProcessTaskEntities",
                columns: new[] { "DoneAt", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeProcessTaskEntities_ProcessId",
                table: "EmployeeProcessTaskEntities",
                column: "ProcessId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcessTemplateEntities_PositionMasterId",
                table: "ProcessTemplateEntities",
                column: "PositionMasterId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcessTemplateItemEntities_TemplateId",
                table: "ProcessTemplateItemEntities",
                column: "TemplateId");

            // Vai trò đã có quyền thì không tự nhận quyền mới, phải thêm ở đây
            migrationBuilder.Sql("""
                INSERT INTO "RolePermissionEntities" ("Id", "RoleId", "PermissionCode", "DataScope", "CreatedAt", "CreatedBy", "IsDeleted")
                SELECT gen_random_uuid(), r."Id", p.code, p.scope, now(), '00000000-0000-0000-0000-000000000000', false
                FROM "RoleEntities" r
                JOIN (VALUES
                    ('HR', 'HUMAN_RESOURCE_PROCESS_VIEW', 'ALL'),
                    ('HR', 'HUMAN_RESOURCE_PROCESS_MANAGE', 'ALL')) AS p(role, code, scope) ON p.role = r."Code"
                WHERE r."IsDeleted" = false
                  AND EXISTS (SELECT 1 FROM "RolePermissionEntities" x WHERE x."RoleId" = r."Id")
                  AND NOT EXISTS (SELECT 1 FROM "RolePermissionEntities" x WHERE x."RoleId" = r."Id" AND x."PermissionCode" = p.code);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EContractConfigEntities");

            migrationBuilder.DropTable(
                name: "EmployeeProcessTaskEntities");

            migrationBuilder.DropTable(
                name: "ProcessTemplateItemEntities");

            migrationBuilder.DropTable(
                name: "EmployeeProcessEntities");

            migrationBuilder.DropTable(
                name: "ProcessTemplateEntities");

            migrationBuilder.DropIndex(
                name: "IX_ContractEntities_ESignRef",
                table: "ContractEntities");

            migrationBuilder.DropColumn(
                name: "TemplateContent",
                table: "ContractTypeEntities");

            migrationBuilder.DropColumn(
                name: "ESignMessage",
                table: "ContractEntities");

            migrationBuilder.DropColumn(
                name: "ESignRef",
                table: "ContractEntities");

            migrationBuilder.DropColumn(
                name: "ESignSentAt",
                table: "ContractEntities");

            migrationBuilder.DropColumn(
                name: "ESignStatus",
                table: "ContractEntities");

            migrationBuilder.DropColumn(
                name: "ESignUrl",
                table: "ContractEntities");

            migrationBuilder.DropColumn(
                name: "NationalId",
                table: "ContractEntities");
        }
    }
}

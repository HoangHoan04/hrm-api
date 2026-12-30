using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PayslipEmailAndInquiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PayslipEmailedAt",
                table: "SalaryEntities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayslipSalaryId",
                table: "OutboxMessageEntities",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SalaryInquiryEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SalaryId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    LineItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    ItemName = table.Column<string>(type: "text", nullable: true),
                    ItemAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    LastMessageAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalaryInquiryEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalaryInquiryEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SalaryInquiryEntities_SalaryEntities_SalaryId",
                        column: x => x.SalaryId,
                        principalTable: "SalaryEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SalaryInquiryMessageEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InquiryId = table.Column<Guid>(type: "uuid", nullable: false),
                    SenderUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    SenderName = table.Column<string>(type: "text", nullable: false),
                    FromEmployee = table.Column<bool>(type: "boolean", nullable: false),
                    Content = table.Column<string>(type: "text", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalaryInquiryMessageEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalaryInquiryMessageEntities_SalaryInquiryEntities_InquiryId",
                        column: x => x.InquiryId,
                        principalTable: "SalaryInquiryEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalaryInquiryEntities_EmployeeId",
                table: "SalaryInquiryEntities",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_SalaryInquiryEntities_SalaryId",
                table: "SalaryInquiryEntities",
                column: "SalaryId");

            migrationBuilder.CreateIndex(
                name: "IX_SalaryInquiryEntities_Status_LastMessageAt",
                table: "SalaryInquiryEntities",
                columns: new[] { "Status", "LastMessageAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SalaryInquiryMessageEntities_InquiryId",
                table: "SalaryInquiryMessageEntities",
                column: "InquiryId");

            // Vai trò nào duyệt lương thì xem và trả lời được thắc mắc phiếu lương
            migrationBuilder.Sql("""
                INSERT INTO "RolePermissionEntities" ("Id", "RoleId", "PermissionCode", "DataScope", "CreatedAt", "CreatedBy", "IsDeleted")
                SELECT gen_random_uuid(), p."RoleId", c.code, p."DataScope", now(), p."CreatedBy", FALSE
                FROM "RolePermissionEntities" p
                CROSS JOIN (VALUES ('PAYROLL_INQUIRY_VIEW'), ('PAYROLL_INQUIRY_REPLY')) AS c(code)
                WHERE p."PermissionCode" = 'PAYROLL_SALARY_APPROVE' AND NOT p."IsDeleted"
                    AND NOT EXISTS (SELECT 1 FROM "RolePermissionEntities" e WHERE e."RoleId" = p."RoleId" AND e."PermissionCode" = c.code);
                """);

            // Đường dẫn này cần đăng nhập nên ứng dụng không mở được; phiếu lương nay tải bằng PDF
            migrationBuilder.Sql("""UPDATE "SalaryEntities" SET "PayslipFileUrl" = NULL WHERE "PayslipFileUrl" LIKE '/api/v1/salary/payslip-html%';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SalaryInquiryMessageEntities");

            migrationBuilder.DropTable(
                name: "SalaryInquiryEntities");

            migrationBuilder.DropColumn(
                name: "PayslipEmailedAt",
                table: "SalaryEntities");

            migrationBuilder.DropColumn(
                name: "PayslipSalaryId",
                table: "OutboxMessageEntities");
        }
    }
}

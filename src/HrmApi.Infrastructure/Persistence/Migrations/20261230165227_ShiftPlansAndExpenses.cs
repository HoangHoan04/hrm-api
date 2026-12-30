using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShiftPlansAndExpenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BlockMockedLocation",
                table: "TimeKeepingStandardEntities",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "ExpenseClaimEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    IsTrip = table.Column<bool>(type: "boolean", nullable: false),
                    Destination = table.Column<string>(type: "text", nullable: true),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric", nullable: false),
                    ApprovedAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    PayWithSalary = table.Column<bool>(type: "boolean", nullable: false),
                    PayYear = table.Column<int>(type: "integer", nullable: true),
                    PayMonth = table.Column<int>(type: "integer", nullable: true),
                    PaidAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ApproverId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewNote = table.Column<string>(type: "text", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseClaimEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExpenseClaimEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseLimitEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "text", nullable: false),
                    PositionMasterId = table.Column<Guid>(type: "uuid", nullable: true),
                    MaxPerDay = table.Column<decimal>(type: "numeric", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseLimitEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExpenseLimitEntities_PositionMasterEntities_PositionMasterId",
                        column: x => x.PositionMasterId,
                        principalTable: "PositionMasterEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PunchAlertEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Detail = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    ReviewedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewNote = table.Column<string>(type: "text", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchAlertEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PunchAlertEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PunchLogEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsCheckIn = table.Column<bool>(type: "boolean", nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    DeviceId = table.Column<string>(type: "text", nullable: true),
                    DeviceName = table.Column<string>(type: "text", nullable: true),
                    Latitude = table.Column<double>(type: "double precision", nullable: true),
                    Longitude = table.Column<double>(type: "double precision", nullable: true),
                    AccuracyMeters = table.Column<double>(type: "double precision", nullable: true),
                    IsMocked = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchLogEntities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ShiftDemandEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShiftMasterId = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    DayOfWeek = table.Column<int>(type: "integer", nullable: false),
                    Required = table.Column<int>(type: "integer", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftDemandEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShiftDemandEntities_BranchEntities_BranchId",
                        column: x => x.BranchId,
                        principalTable: "BranchEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ShiftDemandEntities_DepartmentEntities_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "DepartmentEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ShiftDemandEntities_ShiftMasterEntities_ShiftMasterId",
                        column: x => x.ShiftMasterId,
                        principalTable: "ShiftMasterEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ShiftRegistrationEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ShiftMasterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Note = table.Column<string>(type: "text", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftRegistrationEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShiftRegistrationEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ShiftRegistrationEntities_ShiftMasterEntities_ShiftMasterId",
                        column: x => x.ShiftMasterId,
                        principalTable: "ShiftMasterEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ShiftSwapEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PeerEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    PeerWorkDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    ApproverId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewNote = table.Column<string>(type: "text", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftSwapEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShiftSwapEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ShiftSwapEntities_EmployeeEntities_PeerEmployeeId",
                        column: x => x.PeerEmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseItemEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "text", nullable: false),
                    SpentOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "text", nullable: true),
                    InvoiceUrl = table.Column<string>(type: "text", nullable: true),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseItemEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExpenseItemEntities_ExpenseClaimEntities_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "ExpenseClaimEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimEntities_EmployeeId",
                table: "ExpenseClaimEntities",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimEntities_Status_PayYear_PayMonth",
                table: "ExpenseClaimEntities",
                columns: new[] { "Status", "PayYear", "PayMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseItemEntities_ClaimId",
                table: "ExpenseItemEntities",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseLimitEntities_PositionMasterId",
                table: "ExpenseLimitEntities",
                column: "PositionMasterId");

            migrationBuilder.CreateIndex(
                name: "IX_PunchAlertEntities_EmployeeId",
                table: "PunchAlertEntities",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_PunchAlertEntities_Status_WorkDate",
                table: "PunchAlertEntities",
                columns: new[] { "Status", "WorkDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PunchLogEntities_DeviceId_WorkDate",
                table: "PunchLogEntities",
                columns: new[] { "DeviceId", "WorkDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PunchLogEntities_EmployeeId_At",
                table: "PunchLogEntities",
                columns: new[] { "EmployeeId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftDemandEntities_BranchId",
                table: "ShiftDemandEntities",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftDemandEntities_DepartmentId",
                table: "ShiftDemandEntities",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftDemandEntities_ShiftMasterId",
                table: "ShiftDemandEntities",
                column: "ShiftMasterId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftRegistrationEntities_EmployeeId",
                table: "ShiftRegistrationEntities",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftRegistrationEntities_ShiftMasterId",
                table: "ShiftRegistrationEntities",
                column: "ShiftMasterId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftRegistrationEntities_WorkDate_EmployeeId",
                table: "ShiftRegistrationEntities",
                columns: new[] { "WorkDate", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftSwapEntities_EmployeeId",
                table: "ShiftSwapEntities",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftSwapEntities_PeerEmployeeId",
                table: "ShiftSwapEntities",
                column: "PeerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftSwapEntities_Status",
                table: "ShiftSwapEntities",
                column: "Status");

            // Vai trò đã có quyền thì không tự nhận quyền mới, phải thêm ở đây
            migrationBuilder.Sql("""
                INSERT INTO "RolePermissionEntities" ("Id", "RoleId", "PermissionCode", "DataScope", "CreatedAt", "CreatedBy", "IsDeleted")
                SELECT gen_random_uuid(), r."Id", p.code, p.scope, now(), '00000000-0000-0000-0000-000000000000', false
                FROM "RoleEntities" r
                JOIN (VALUES
                    ('HR', 'OPERATE_SHIFT_SWAP_VIEW', 'ALL'),
                    ('MANAGER', 'OPERATE_SHIFT_SWAP_VIEW', 'DEPARTMENT'),
                    ('HR', 'OPERATE_SHIFT_SWAP_APPROVE', 'ALL'),
                    ('MANAGER', 'OPERATE_SHIFT_SWAP_APPROVE', 'DEPARTMENT'),
                    ('HR', 'OPERATE_PUNCH_ALERT_VIEW', 'ALL'),
                    ('MANAGER', 'OPERATE_PUNCH_ALERT_VIEW', 'DEPARTMENT'),
                    ('HR', 'OPERATE_PUNCH_ALERT_REVIEW', 'ALL'),
                    ('HR', 'PAYROLL_EXPENSE_VIEW', 'ALL'),
                    ('MANAGER', 'PAYROLL_EXPENSE_VIEW', 'DEPARTMENT'),
                    ('HR', 'PAYROLL_EXPENSE_APPROVE', 'ALL'),
                    ('MANAGER', 'PAYROLL_EXPENSE_APPROVE', 'DEPARTMENT'),
                    ('HR', 'PAYROLL_EXPENSE_MANAGE', 'ALL')) AS p(role, code, scope) ON p.role = r."Code"
                WHERE r."IsDeleted" = false
                  AND EXISTS (SELECT 1 FROM "RolePermissionEntities" x WHERE x."RoleId" = r."Id")
                  AND NOT EXISTS (SELECT 1 FROM "RolePermissionEntities" x WHERE x."RoleId" = r."Id" AND x."PermissionCode" = p.code);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExpenseItemEntities");

            migrationBuilder.DropTable(
                name: "ExpenseLimitEntities");

            migrationBuilder.DropTable(
                name: "PunchAlertEntities");

            migrationBuilder.DropTable(
                name: "PunchLogEntities");

            migrationBuilder.DropTable(
                name: "ShiftDemandEntities");

            migrationBuilder.DropTable(
                name: "ShiftRegistrationEntities");

            migrationBuilder.DropTable(
                name: "ShiftSwapEntities");

            migrationBuilder.DropTable(
                name: "ExpenseClaimEntities");

            migrationBuilder.DropColumn(
                name: "BlockMockedLocation",
                table: "TimeKeepingStandardEntities");
        }
    }
}

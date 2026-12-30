using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VariablePay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsTaxable",
                table: "SalaryLineItemEntities",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            // Phiếu từ 2026 đã được miễn thuế tiền làm thêm và làm đêm
            migrationBuilder.Sql("""
                UPDATE "SalaryLineItemEntities" l SET "IsTaxable" = false
                FROM "SalaryEntities" s
                WHERE s."Id" = l."SalaryId" AND s."Year" >= 2026 AND l."ItemCode" IN ('OVERTIME', 'NIGHT');
                """);

            migrationBuilder.CreateTable(
                name: "CommissionEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    Reference = table.Column<string>(type: "text", nullable: true),
                    BaseAmount = table.Column<decimal>(type: "numeric", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: false),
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
                    table.PrimaryKey("PK_CommissionEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommissionEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PieceRateEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Unit = table.Column<string>(type: "text", nullable: true),
                    UnitPrice = table.Column<decimal>(type: "numeric", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("PK_PieceRateEntities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalaryFormulaEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    ItemType = table.Column<string>(type: "text", nullable: false),
                    Expression = table.Column<string>(type: "text", nullable: false),
                    IsTaxable = table.Column<bool>(type: "boolean", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    SalaryConfigId = table.Column<Guid>(type: "uuid", nullable: true),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("PK_SalaryFormulaEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalaryFormulaEntities_SalaryConfigEntities_SalaryConfigId",
                        column: x => x.SalaryConfigId,
                        principalTable: "SalaryConfigEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PieceWorkEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PieceRateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: false),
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
                    table.PrimaryKey("PK_PieceWorkEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PieceWorkEntities_EmployeeEntities_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PieceWorkEntities_PieceRateEntities_PieceRateId",
                        column: x => x.PieceRateId,
                        principalTable: "PieceRateEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommissionEntities_EmployeeId",
                table: "CommissionEntities",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_CommissionEntities_Year_Month_EmployeeId",
                table: "CommissionEntities",
                columns: new[] { "Year", "Month", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PieceRateEntities_Code",
                table: "PieceRateEntities",
                column: "Code");

            migrationBuilder.CreateIndex(
                name: "IX_PieceWorkEntities_EmployeeId",
                table: "PieceWorkEntities",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_PieceWorkEntities_PieceRateId",
                table: "PieceWorkEntities",
                column: "PieceRateId");

            migrationBuilder.CreateIndex(
                name: "IX_PieceWorkEntities_WorkDate_EmployeeId",
                table: "PieceWorkEntities",
                columns: new[] { "WorkDate", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalaryFormulaEntities_Code",
                table: "SalaryFormulaEntities",
                column: "Code");

            migrationBuilder.CreateIndex(
                name: "IX_SalaryFormulaEntities_SalaryConfigId",
                table: "SalaryFormulaEntities",
                column: "SalaryConfigId");

            // Vai trò đã có quyền thì không tự nhận quyền mới, phải thêm ở đây
            migrationBuilder.Sql("""
                INSERT INTO "RolePermissionEntities" ("Id", "RoleId", "PermissionCode", "DataScope", "CreatedAt", "CreatedBy", "IsDeleted")
                SELECT gen_random_uuid(), r."Id", p.code, p.scope, now(), '00000000-0000-0000-0000-000000000000', false
                FROM "RoleEntities" r
                JOIN (VALUES
                    ('HR', 'PAYROLL_PIECEWORK_VIEW', 'ALL'),
                    ('MANAGER', 'PAYROLL_PIECEWORK_VIEW', 'DEPARTMENT'),
                    ('HR', 'PAYROLL_PIECEWORK_MANAGE', 'ALL')) AS p(role, code, scope) ON p.role = r."Code"
                WHERE r."IsDeleted" = false
                  AND EXISTS (SELECT 1 FROM "RolePermissionEntities" x WHERE x."RoleId" = r."Id")
                  AND NOT EXISTS (SELECT 1 FROM "RolePermissionEntities" x WHERE x."RoleId" = r."Id" AND x."PermissionCode" = p.code);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommissionEntities");

            migrationBuilder.DropTable(
                name: "PieceWorkEntities");

            migrationBuilder.DropTable(
                name: "SalaryFormulaEntities");

            migrationBuilder.DropTable(
                name: "PieceRateEntities");

            migrationBuilder.DropColumn(
                name: "IsTaxable",
                table: "SalaryLineItemEntities");
        }
    }
}

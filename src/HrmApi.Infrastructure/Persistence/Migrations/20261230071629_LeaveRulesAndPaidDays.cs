using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LeaveRulesAndPaidDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "HolidayDays",
                table: "TimekeepingSummaryEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "OtDayOffMinutes",
                table: "TimekeepingSummaryEntities",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OtHolidayMinutes",
                table: "TimekeepingSummaryEntities",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "OtNightWeightedMinutes",
                table: "TimekeepingSummaryEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PaidDays",
                table: "TimekeepingSummaryEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PaidLeaveDays",
                table: "TimekeepingSummaryEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "UnpaidLeaveDays",
                table: "TimekeepingSummaryEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "OtDayOffMinutes",
                table: "TimekeepingEntities",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OtHolidayMinutes",
                table: "TimekeepingEntities",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "OtNightWeightedMinutes",
                table: "TimekeepingEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<TimeSpan>(
                name: "FromTime",
                table: "RegisterDayOffEntities",
                type: "interval",
                nullable: true);

            migrationBuilder.AddColumn<TimeSpan>(
                name: "ToTime",
                table: "RegisterDayOffEntities",
                type: "interval",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalHours",
                table: "RegisterDayOffEntities",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowHourly",
                table: "DayOffConfigEntities",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutoAllocate",
                table: "DayOffConfigEntities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "CarryOverExpiryMonth",
                table: "DayOffConfigEntities",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CarryOverMaxDays",
                table: "DayOffConfigEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "ProrateFirstYear",
                table: "DayOffConfigEntities",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "SeniorityStepYears",
                table: "DayOffConfigEntities",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "AllocatedAt",
                table: "DayOffConfigEmployeeEntities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CarriedDays",
                table: "DayOffConfigEmployeeEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "CarryExpiresOn",
                table: "DayOffConfigEmployeeEntities",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SeniorityDays",
                table: "DayOffConfigEmployeeEntities",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            // Giữ nguyên số ngày trả lương của bảng công và quỹ phép đã có
            migrationBuilder.Sql("""UPDATE "TimekeepingSummaryEntities" SET "PaidDays" = "WorkingDays";""");
            migrationBuilder.Sql("""UPDATE "DayOffConfigEmployeeEntities" SET "AllocatedAt" = "CreatedAt";""");
            migrationBuilder.Sql("""
                UPDATE "TimekeepingEntities" t
                SET "OtDayOffMinutes" = CASE WHEN o."OtType" = 'DAY_OFF' THEN t."OtMinutes" ELSE 0 END,
                    "OtHolidayMinutes" = CASE WHEN o."OtType" = 'HOLIDAY' THEN t."OtMinutes" ELSE 0 END
                FROM "OvertimeRequestEntities" o
                WHERE o."EmployeeId" = t."EmployeeId" AND o."WorkDate" = t."WorkDate" AND o."Status" = 'APPROVED'
                  AND NOT o."IsDeleted" AND NOT t."IsDeleted" AND o."OtType" IN ('DAY_OFF', 'HOLIDAY') AND t."OtMinutes" > 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HolidayDays",
                table: "TimekeepingSummaryEntities");

            migrationBuilder.DropColumn(
                name: "OtDayOffMinutes",
                table: "TimekeepingSummaryEntities");

            migrationBuilder.DropColumn(
                name: "OtHolidayMinutes",
                table: "TimekeepingSummaryEntities");

            migrationBuilder.DropColumn(
                name: "OtNightWeightedMinutes",
                table: "TimekeepingSummaryEntities");

            migrationBuilder.DropColumn(
                name: "PaidDays",
                table: "TimekeepingSummaryEntities");

            migrationBuilder.DropColumn(
                name: "PaidLeaveDays",
                table: "TimekeepingSummaryEntities");

            migrationBuilder.DropColumn(
                name: "UnpaidLeaveDays",
                table: "TimekeepingSummaryEntities");

            migrationBuilder.DropColumn(
                name: "OtDayOffMinutes",
                table: "TimekeepingEntities");

            migrationBuilder.DropColumn(
                name: "OtHolidayMinutes",
                table: "TimekeepingEntities");

            migrationBuilder.DropColumn(
                name: "OtNightWeightedMinutes",
                table: "TimekeepingEntities");

            migrationBuilder.DropColumn(
                name: "FromTime",
                table: "RegisterDayOffEntities");

            migrationBuilder.DropColumn(
                name: "ToTime",
                table: "RegisterDayOffEntities");

            migrationBuilder.DropColumn(
                name: "TotalHours",
                table: "RegisterDayOffEntities");

            migrationBuilder.DropColumn(
                name: "AllowHourly",
                table: "DayOffConfigEntities");

            migrationBuilder.DropColumn(
                name: "AutoAllocate",
                table: "DayOffConfigEntities");

            migrationBuilder.DropColumn(
                name: "CarryOverExpiryMonth",
                table: "DayOffConfigEntities");

            migrationBuilder.DropColumn(
                name: "CarryOverMaxDays",
                table: "DayOffConfigEntities");

            migrationBuilder.DropColumn(
                name: "ProrateFirstYear",
                table: "DayOffConfigEntities");

            migrationBuilder.DropColumn(
                name: "SeniorityStepYears",
                table: "DayOffConfigEntities");

            migrationBuilder.DropColumn(
                name: "AllocatedAt",
                table: "DayOffConfigEmployeeEntities");

            migrationBuilder.DropColumn(
                name: "CarriedDays",
                table: "DayOffConfigEmployeeEntities");

            migrationBuilder.DropColumn(
                name: "CarryExpiresOn",
                table: "DayOffConfigEmployeeEntities");

            migrationBuilder.DropColumn(
                name: "SeniorityDays",
                table: "DayOffConfigEmployeeEntities");
        }
    }
}

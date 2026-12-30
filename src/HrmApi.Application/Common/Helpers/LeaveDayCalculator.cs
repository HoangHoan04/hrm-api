using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Common.Helpers
{
    public static class LeaveDayCalculator
    {
        public static async Task<decimal> CountWorkingDaysAsync(
            IApplicationDbContext context,
            DateOnly from,
            DateOnly to,
            Guid? companyId,
            LeaveSession session = LeaveSession.FULL,
            CancellationToken cancellationToken = default)
        {
            SaturdayPolicy satPolicy = await ResolveSaturdayPolicyAsync(context, companyId, cancellationToken);
            HashSet<DateOnly> holidays = await LoadHolidayDatesAsync(context, from, to, companyId, cancellationToken);

            decimal total = 0;
            for (DateOnly d = from; d <= to; d = d.AddDays(1))
            {
                decimal weight = DayWeight(d, satPolicy, holidays);
                if (weight <= 0)
                {
                    continue;
                }

                if (session is LeaveSession.AM or LeaveSession.PM)
                {
                    total += Math.Min(0.5m, weight);
                }
                else
                {
                    total += weight;
                }
            }

            return total;
        }

        public static async Task<List<DateOnly>> GetWorkingDatesAsync(
            IApplicationDbContext context,
            DateOnly from,
            DateOnly to,
            Guid? companyId,
            CancellationToken cancellationToken = default)
        {
            SaturdayPolicy satPolicy = await ResolveSaturdayPolicyAsync(context, companyId, cancellationToken);
            HashSet<DateOnly> holidays = await LoadHolidayDatesAsync(context, from, to, companyId, cancellationToken);
            List<DateOnly> dates = [];
            for (DateOnly d = from; d <= to; d = d.AddDays(1))
            {
                if (DayWeight(d, satPolicy, holidays) > 0)
                {
                    dates.Add(d);
                }
            }
            return dates;
        }

        public static decimal DayWeight(DateOnly d, SaturdayPolicy satPolicy, HashSet<DateOnly> holidays)
        {
            if (holidays.Contains(d))
            {
                return 0;
            }

            return d.DayOfWeek == DayOfWeek.Sunday
                ? 0
                : d.DayOfWeek == DayOfWeek.Saturday
                ? satPolicy switch
                {
                    SaturdayPolicy.Off => 0,
                    SaturdayPolicy.Half => 0.5m,
                    _ => 1m,
                }
                : 1m;
        }

        public static async Task<SaturdayPolicy> ResolveSaturdayPolicyAsync(
            IApplicationDbContext context,
            Guid? companyId,
            CancellationToken cancellationToken)
        {
            if (!companyId.HasValue)
            {
                return SaturdayPolicy.Work;
            }

            SaturdayPolicy? policy = await context.CompanyEntities.AsNoTracking()
                .Where(x => x.Id == companyId.Value)
                .Select(x => (SaturdayPolicy?)x.SaturdayPolicy)
                .FirstOrDefaultAsync(cancellationToken);
            return policy ?? SaturdayPolicy.Work;
        }

        public static async Task<HashSet<DateOnly>> LoadHolidayDatesAsync(
            IApplicationDbContext context,
            DateOnly from,
            DateOnly to,
            Guid? companyId,
            CancellationToken cancellationToken)
        {
            List<PublicHolidayEntity> holidays = await context.PublicHolidayEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.IsActive
                    && (x.CompanyId == null || (companyId.HasValue && x.CompanyId == companyId)))
                .ToListAsync(cancellationToken);

            HashSet<DateOnly> set = [];
            for (DateOnly d = from; d <= to; d = d.AddDays(1))
            {
                foreach (PublicHolidayEntity h in holidays)
                {
                    if (h.IsRecurringYearly)
                    {
                        if (h.HolidayDate.Month == d.Month && h.HolidayDate.Day == d.Day)
                        {
                            _ = set.Add(d);
                        }
                    }
                    else if (h.HolidayDate == d)
                    {
                        _ = set.Add(d);
                    }
                }
            }
            return set;
        }
    }

    public static class LeaveApproverResolver
    {
        public static async Task<Guid?> ResolveAsync(
            IApplicationDbContext context,
            Guid employeeId,
            CancellationToken cancellationToken)
        {
            var emp = await context.EmployeeEntities.AsNoTracking()
                .Where(x => x.Id == employeeId && !x.IsDeleted)
                .Select(x => new { x.PartId, x.DepartmentId, x.BranchId, x.CompanyId })
                .FirstOrDefaultAsync(cancellationToken);
            if (emp == null)
            {
                return null;
            }

            if (emp.PartId.HasValue)
            {
                Guid? partMgr = await context.PartEntities.AsNoTracking()
                    .Where(x => x.Id == emp.PartId.Value && !x.IsDeleted)
                    .Select(x => x.ManagerId)
                    .FirstOrDefaultAsync(cancellationToken);
                if (partMgr.HasValue && partMgr != Guid.Empty && partMgr != employeeId)
                {
                    return partMgr;
                }
            }

            if (emp.DepartmentId.HasValue)
            {
                Guid? deptMgr = await context.DepartmentEntities.AsNoTracking()
                    .Where(x => x.Id == emp.DepartmentId.Value && !x.IsDeleted)
                    .Select(x => x.ManagerId)
                    .FirstOrDefaultAsync(cancellationToken);
                if (deptMgr.HasValue && deptMgr != Guid.Empty && deptMgr != employeeId)
                {
                    return deptMgr;
                }
            }

            if (emp.BranchId.HasValue)
            {
                Guid? branchMgr = await context.BranchEntities.AsNoTracking()
                    .Where(x => x.Id == emp.BranchId.Value && !x.IsDeleted)
                    .Select(x => x.ManagerId)
                    .FirstOrDefaultAsync(cancellationToken);
                if (branchMgr.HasValue && branchMgr != Guid.Empty && branchMgr != employeeId)
                {
                    return branchMgr;
                }
            }
            else if (emp.CompanyId.HasValue)
            {
                Guid? hqMgr = await context.BranchEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.CompanyId == emp.CompanyId && x.ManagerId != null)
                    .OrderByDescending(x => x.IsHeadQuarter)
                    .Select(x => x.ManagerId)
                    .FirstOrDefaultAsync(cancellationToken);
                if (hqMgr.HasValue && hqMgr != Guid.Empty && hqMgr != employeeId)
                {
                    return hqMgr;
                }
            }

            return null;
        }
    }
}

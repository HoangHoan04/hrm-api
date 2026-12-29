using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.MobileTimekeeping.Queries;
using HrmApi.Application.Features.RegisterDayOffs.Queries;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Permission;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Application.Features.Auth;

/// <summary>Thông tin tài khoản đang đăng nhập và hồ sơ nhân viên đi kèm.</summary>
public sealed class ProfileService(
    IApplicationDbContext context, AuthUserStore users, ICurrentUserService currentUser, IMediator mediator, ILogger<ProfileService> logger)
{
    public async Task<object> GetAsync(CancellationToken ct)
    {
        var user = await context.UserEntities
            .Include(u => u.Employee).ThenInclude(e => e!.Company)
            .Include(u => u.Employee).ThenInclude(e => e!.Branch)
            .Include(u => u.Employee).ThenInclude(e => e!.Department)
            .Include(u => u.Employee).ThenInclude(e => e!.Part)
            .Include(u => u.Employee).ThenInclude(e => e!.Position).ThenInclude(p => p!.PositionMaster)
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct);

        if (user == null || !user.IsActive)
        {
            throw AppException.Unauthorized("Tài khoản không tồn tại hoặc đã bị khóa.");
        }

        // Một số tài khoản chỉ được liên kết qua EmployeeEntities.UserId
        EmployeeEntity? employee = user.Employee;
        if (employee == null)
        {
            employee = await context.EmployeeEntities
                .Include(e => e.Company)
                .Include(e => e.Branch)
                .Include(e => e.Department)
                .Include(e => e.Part)
                .Include(e => e.Position).ThenInclude(p => p!.PositionMaster)
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.UserId == user.Id && !e.IsDeleted, ct);
        }

        (List<string> roles, List<string> permissions) = await users.LoadAccessAsync(user, ct);

        var primaryRole = roles.FirstOrDefault() ?? RoleCodes.Employee;
        var displayName = employee != null
            ? (!string.IsNullOrWhiteSpace(employee.FullName)
                ? employee.FullName!.Trim()
                : $"{employee.LastName} {employee.FirstName}".Trim())
            : user.Username;

        var stats = employee != null ? await LoadProfileStatsAsync(ct) : null;

        return new
        {
            id = user.Id,
            username = user.Username,
            // email = email cá nhân (liên hệ); loginEmail = email công ty dùng để đăng nhập
            email = AuthUserStore.FirstNonEmpty(employee?.Email, user.Email) ?? "",
            loginEmail = AuthUserStore.FirstNonEmpty(employee?.CompanyEmail, user.Username),
            fullName = displayName,
            role = primaryRole,
            type = user.Type,
            employeeId = employee?.Id ?? user.EmployeeId,
            companyId = employee?.CompanyId ?? user.CompanyId,
            branchId = employee?.BranchId ?? user.BranchId,
            mustChangePassword = user.MustChangePassword,
            twoFactorEnabled = user.TwoFactorEnabled,
            roles,
            permissions,

            // Thông tin hồ sơ nhân viên (dùng cho tab Hồ sơ trên mobile)
            employeeCode = employee?.Code,
            firstName = employee?.FirstName,
            lastName = employee?.LastName,
            gender = employee?.Gender,
            avatarUrl = employee?.AvatarUrl,
            phone = AuthUserStore.FirstNonEmpty(employee?.Phone, user.PhoneNumber),
            phoneNumber = AuthUserStore.FirstNonEmpty(employee?.Phone, user.PhoneNumber),
            companyEmail = employee?.CompanyEmail,
            dateOfBirth = FormatDate(employee?.DayOfBirth),
            address = AuthUserStore.FirstNonEmpty(employee?.NowAddress, employee?.PermanentAddress),
            permanentAddress = employee?.PermanentAddress,
            departmentId = employee?.DepartmentId,
            partId = employee?.PartId,
            positionId = employee?.PositionId,
            companyName = employee?.Company?.Name,
            branchName = employee?.Branch?.Name,
            departmentName = employee?.Department?.Name,
            partName = AuthUserStore.FirstNonEmpty(employee?.Part?.Name, employee?.Part?.Code),
            positionName = employee?.Position?.PositionMaster?.Name,
            joinDate = FormatDate(employee?.JoinDate),
            status = employee?.Status,
            level = employee?.Level,
            workingMode = employee?.WorkingMode,
            contractType = employee?.ContractType,
            bankAccountNumber = employee?.BankAccountNumber,
            bankName = employee?.BankName,
            stats
        };
    }

    /// <summary>
    /// Nhân viên tự cập nhật email cá nhân, số điện thoại và ảnh đại diện. KHÔNG đổi tài khoản đăng nhập:
    /// tên đăng nhập luôn là email công ty, do quản trị viên quản lý trên hồ sơ nhân viên.
    /// </summary>
    public async Task<AuthMessageDto> UpdateAsync(UpdateProfileRequest request, CancellationToken ct)
    {
        UserEntity user = await users.GetCurrentAsync(ct);
        EmployeeEntity? employee = user.Employee
            ?? await context.EmployeeEntities.FirstOrDefaultAsync(e => e.UserId == user.Id && !e.IsDeleted, ct);

        string email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        string phone = (request.PhoneNumber ?? string.Empty).Trim();
        string? avatarUrl = string.IsNullOrWhiteSpace(request.AvatarUrl) ? null : request.AvatarUrl.Trim();

        if (string.IsNullOrWhiteSpace(email))
        {
            throw AppException.BadRequest("Vui lòng nhập email.");
        }
        if (!System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
        {
            throw AppException.BadRequest("Email không hợp lệ.");
        }
        if (phone.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(phone, @"^\+?[0-9 .\-()]{8,20}$"))
        {
            throw AppException.BadRequest("Số điện thoại không hợp lệ.");
        }

        if (phone.Length > 0)
        {
            user.PhoneNumber = phone;
        }
        user.UpdatedAt = DateTime.UtcNow;

        if (employee != null)
        {
            // Email cá nhân chỉ là thông tin liên hệ, không phải tài khoản đăng nhập
            employee.Email = email;
            if (phone.Length > 0) employee.Phone = phone;
            if (avatarUrl != null) employee.AvatarUrl = avatarUrl;
            employee.UpdatedAt = DateTime.UtcNow;
        }

        _ = await context.SaveChangesAsync(ct);
        return new AuthMessageDto("Cập nhật thông tin thành công.");
    }

    /// <summary>
    /// Thống kê tháng hiện tại cho tab Hồ sơ. Dùng lại các query của chấm công / nghỉ phép trên mobile
    /// để số liệu khớp với các tab khác. Lỗi ở đây không được làm hỏng việc tải hồ sơ.
    /// </summary>
    private async Task<object?> LoadProfileStatsAsync(CancellationToken ct)
    {
        int? workDays = null, onTimeDays = null, lateDays = null, absentDays = null, leaveDaysThisMonth = null;
        decimal? leaveRemaining = null;
        var now = DateTime.Now;

        try
        {
            var month = await mediator.Send(new GetMobileMonthQuery { Year = now.Year, Month = now.Month }, ct);
            workDays = month.OnTimeDays + month.LateDays + month.EarlyDays;
            onTimeDays = month.OnTimeDays;
            lateDays = month.LateDays;
            absentDays = month.AbsentDays;
            leaveDaysThisMonth = month.LeaveDays;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[Profile] Không tải được thống kê chấm công tháng.");
        }

        try
        {
            var balance = await mediator.Send(new GetMyLeaveBalanceQuery { Year = now.Year }, ct);
            leaveRemaining = balance.AnnualRemaining;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[Profile] Không tải được số ngày phép còn lại.");
        }

        return new
        {
            workDaysThisMonth = workDays,
            onTimeDays,
            lateDays,
            absentDays,
            leaveDaysThisMonth,
            leaveDaysRemaining = leaveRemaining
        };
    }

    private static string? FormatDate(DateTime? value)
        => value.HasValue && value.Value.Year > 1900 ? value.Value.ToString("dd/MM/yyyy") : null;
}

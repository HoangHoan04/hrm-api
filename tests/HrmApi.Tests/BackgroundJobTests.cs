using HrmApi.Application.Features.Notifications;
using HrmApi.Application.Features.Settings;
using HrmApi.Domain.Entities.Asset;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class BackgroundJobTests(ApiFactory api)
{
    private async Task<T> SendAsync<T>(IRequest<T> request)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(request);
    }

    [Fact]
    public async Task Nhắc_chấm_công_và_chúc_sinh_nhật_mỗi_ngày_một_lần()
    {
        var companyId = await api.CompanyAsync();
        DateTime now = HrmApi.Application.Common.Helpers.BusinessDateHelper.Today().ToDateTime(new TimeOnly(9, 10));
        var (id, _) = await api.EmployeeAsync(companyId, configure: x => x.DayOfBirth = DateTime.SpecifyKind(now.Date.AddYears(-30), DateTimeKind.Utc));
        await api.WithDbAsync(async db =>
        {
            ShiftMasterEntity shift = new() { Code = People.Code("CA"), Name = "Sáng", StartTime = new TimeSpan(9, 0, 0), EndTime = new TimeSpan(18, 0, 0) };
            db.AddRange(shift, new WorkScheduledEmployeeEntity { EmployeeId = id, ShiftMasterId = shift.Id, WorkDate = DateOnly.FromDateTime(now) });
            return await db.SaveChangesAsync();
        });

        await SendAsync(new SendRemindersCommand { Now = now });
        await SendAsync(new SendRemindersCommand { Now = now.AddMinutes(5) });

        var types = await api.WithDbAsync(db => db.NotificationEntities.Where(x => x.EmployeeId == id).Select(x => x.Type).ToListAsync());
        Assert.Equal([NotificationType.Announcement, NotificationType.Attendance], types.Order());
    }

    [Fact]
    public async Task Xóa_hẳn_dữ_liệu_cũ_nhưng_giữ_dòng_còn_được_dùng()
    {
        DateTime old = DateTime.UtcNow.AddYears(-3);
        AssetTypeEntity used = new() { Code = People.Code("T"), Name = "Đang dùng", IsDeleted = true, CreatedAt = old, UpdatedAt = old };
        AssetTypeEntity unused = new() { Code = People.Code("T"), Name = "Bỏ", IsDeleted = true, CreatedAt = old, UpdatedAt = old };
        AssetTypeEntity recent = new() { Code = People.Code("T"), Name = "Mới xóa", IsDeleted = true };
        var companyId = await api.CompanyAsync();
        await api.WithDbAsync(async db =>
        {
            db.AddRange(used, unused, recent,
                new AssetEntity { Code = People.Code("TS"), Name = "Laptop", AssetTypeId = used.Id, CompanyId = companyId },
                new SystemRetentionConfigEntity { SoftDeleteRetentionDays = 365, IsPurgeEnabled = true, CreatedAt = DateTime.UtcNow.AddMinutes(1) });
            return await db.SaveChangesAsync();
        });

        var result = await SendAsync(new SoftDeleteRetentionJobCommand());
        Assert.True(result.DeletedCount > 0);
        var left = await api.WithDbAsync(db => db.AssetTypeEntities.IgnoreQueryFilters()
            .Where(x => x.Id == used.Id || x.Id == unused.Id || x.Id == recent.Id).Select(x => x.Id).ToListAsync());
        Assert.Equal(new[] { used.Id, recent.Id }.Order(), left.Order());
    }
}

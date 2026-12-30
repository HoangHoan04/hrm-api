using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Settings
{
    public class SoftDeleteRetentionJobCommand : IRequest<SoftDeleteRetentionJobResult> { }

    public class SoftDeleteRetentionJobResult
    {
        public int SoftDeleteRetentionDays { get; set; }
        public bool IsPurgeEnabled { get; set; }
        public int DeletedCount { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class SoftDeleteRetentionJobCommandHandler : IRequestHandler<SoftDeleteRetentionJobCommand, SoftDeleteRetentionJobResult>
    {
        /// <summary>Chặn cấu hình nhầm làm mất dữ liệu vừa xóa.</summary>
        private const int MinimumDays = 30;

        private readonly IApplicationDbContext _context;
        private readonly ISoftDeletePurger _purger;
        private readonly IActionLogService _actionLog;

        public SoftDeleteRetentionJobCommandHandler(IApplicationDbContext context, ISoftDeletePurger purger, IActionLogService actionLog)
        {
            _context = context;
            _purger = purger;
            _actionLog = actionLog;
        }

        public async Task<SoftDeleteRetentionJobResult> Handle(SoftDeleteRetentionJobCommand request, CancellationToken cancellationToken)
        {
            SystemRetentionConfigEntity? config = await _context.SystemRetentionConfigEntities
                .AsNoTracking()
                .Where(x => !x.IsDeleted)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            SoftDeleteRetentionJobResult result = new()
            {
                SoftDeleteRetentionDays = Math.Max(MinimumDays, config?.SoftDeleteRetentionDays ?? 365),
                IsPurgeEnabled = config?.IsPurgeEnabled ?? false,
            };
            if (!result.IsPurgeEnabled)
            {
                result.Message = "Chưa bật xóa hẳn dữ liệu đã xóa mềm.";
                return result;
            }

            IReadOnlyDictionary<string, int> deleted = await _purger.PurgeAsync(
                DateTime.UtcNow.AddDays(-result.SoftDeleteRetentionDays), cancellationToken);
            result.DeletedCount = deleted.Values.Sum();
            result.Message = $"Đã xóa hẳn {result.DeletedCount} dòng xóa mềm quá {result.SoftDeleteRetentionDays} ngày.";
            if (result.DeletedCount > 0)
            {
                await _actionLog.LogActionAsync(ActionType.DELETE, "SoftDeleteRetention", null, null, deleted, result.Message);
            }

            return result;
        }
    }
}

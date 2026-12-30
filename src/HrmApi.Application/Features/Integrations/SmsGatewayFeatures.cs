using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Settings;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Integrations
{
    public class GetSmsGatewayConfigsPagedQuery : SettingsPagedQuery, IRequest<PagedResult<SmsGatewayConfigDto>> { }

    public class GetSmsGatewayConfigsPagedQueryHandler : IRequestHandler<GetSmsGatewayConfigsPagedQuery, PagedResult<SmsGatewayConfigDto>>
    {
        private readonly IApplicationDbContext _context;
        private readonly ISecretProtector _protector;
        public GetSmsGatewayConfigsPagedQueryHandler(IApplicationDbContext context, ISecretProtector protector)
        {
            _context = context;
            _protector = protector;
        }

        public async Task<PagedResult<SmsGatewayConfigDto>> Handle(GetSmsGatewayConfigsPagedQuery request, CancellationToken cancellationToken)
        {
            IQueryable<SmsGatewayConfigEntity> query = _context.SmsGatewayConfigEntities.AsNoTracking().Where(x => !x.IsDeleted);
            if (request.IsActive.HasValue)
            {
                query = query.Where(x => x.IsActive == request.IsActive);
            }

            if (!string.IsNullOrWhiteSpace(request.Search))
            {
                string s = request.Search.Trim().ToLower();
                query = query.Where(x => x.Provider.ToLower().Contains(s) || x.ApiUrl.ToLower().Contains(s)
                    || (x.SenderId != null && x.SenderId.ToLower().Contains(s)));
            }

            int pageIndex = request.PageIndex < 1 ? 1 : request.PageIndex;
            int pageSize = request.PageSize < 1 ? 20 : request.PageSize;
            int total = await query.CountAsync(cancellationToken);
            List<SmsGatewayConfigEntity> rows = await query.OrderByDescending(x => x.IsActive).ThenBy(x => x.Provider)
                .Skip((pageIndex - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
            return new PagedResult<SmsGatewayConfigDto>(rows.Select(x => ToDto(x, _protector)).ToList(), total, pageIndex, pageSize);
        }

        internal static SmsGatewayConfigDto ToDto(SmsGatewayConfigEntity e, ISecretProtector protector)
        {
            return new()
            {
                Id = e.Id,
                Provider = e.Provider,
                ApiUrl = e.ApiUrl,
                ApiKey = protector.Mask(e.ApiKey) ?? string.Empty,
                SecretKey = protector.Mask(e.SecretKey),
                SenderId = e.SenderId,
                IsActive = e.IsActive,
                Note = e.Note,
                CreatedAt = e.CreatedAt,
                UpdatedAt = e.UpdatedAt,
            };
        }
    }

    public class GetSmsGatewayConfigByIdQuery : SettingsIdRequest, IRequest<SmsGatewayConfigDto?> { }

    public class GetSmsGatewayConfigByIdQueryHandler : IRequestHandler<GetSmsGatewayConfigByIdQuery, SmsGatewayConfigDto?>
    {
        private readonly IApplicationDbContext _context;
        private readonly ISecretProtector _protector;
        public GetSmsGatewayConfigByIdQueryHandler(IApplicationDbContext context, ISecretProtector protector)
        {
            _context = context;
            _protector = protector;
        }

        public async Task<SmsGatewayConfigDto?> Handle(GetSmsGatewayConfigByIdQuery request, CancellationToken cancellationToken)
        {
            SmsGatewayConfigEntity? e = await _context.SmsGatewayConfigEntities.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            return e == null ? null : GetSmsGatewayConfigsPagedQueryHandler.ToDto(e, _protector);
        }
    }

    public class CreateSmsGatewayConfigCommand : SmsGatewayConfigCommandFields, IRequest<Guid> { }

    public class CreateSmsGatewayConfigCommandHandler : IRequestHandler<CreateSmsGatewayConfigCommand, Guid>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly ISecretProtector _protector;
        public CreateSmsGatewayConfigCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, ISecretProtector protector)
        {
            _context = context;
            _currentUser = currentUser;
            _protector = protector;
        }

        public async Task<Guid> Handle(CreateSmsGatewayConfigCommand request, CancellationToken cancellationToken)
        {
            string provider = Validate(request, null);
            SmsGatewayConfigEntity entity = new()
            {
                Provider = provider,
                ApiUrl = request.ApiUrl?.Trim() ?? string.Empty,
                ApiKey = _protector.Resolve(request.ApiKey, null)!,
                SecretKey = _protector.Resolve(request.SecretKey, null),
                SenderId = string.IsNullOrWhiteSpace(request.SenderId) ? null : request.SenderId.Trim(),
                IsActive = request.IsActive ?? true,
                Note = request.Note,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _currentUser.UserId ?? Guid.Empty,
            };
            _ = _context.SmsGatewayConfigEntities.Add(entity);
            _ = await _context.SaveChangesAsync(cancellationToken);
            return entity.Id;
        }

        /// <returns>Mã nhà cung cấp đã chuẩn hóa.</returns>
        internal static string Validate(SmsGatewayConfigCommandFields request, SmsGatewayConfigEntity? current)
        {
            string provider = request.Provider?.Trim().ToUpperInvariant() ?? string.Empty;
            if (provider is not (SmsProvider.Esms or SmsProvider.Http))
            {
                throw new BusinessException("Nhà cung cấp SMS phải là ESMS hoặc HTTP.");
            }

            if (string.IsNullOrWhiteSpace(request.ApiKey) && string.IsNullOrEmpty(current?.ApiKey))
            {
                throw new BusinessException("ApiKey là bắt buộc.");
            }

            if (provider == SmsProvider.Esms)
            {
                if (string.IsNullOrWhiteSpace(request.SecretKey) && string.IsNullOrEmpty(current?.SecretKey))
                {
                    throw new BusinessException("eSMS cần thêm SecretKey.");
                }

                if (string.IsNullOrWhiteSpace(request.SenderId))
                {
                    throw new BusinessException("eSMS cần tên thương hiệu (brandname) đã đăng ký.");
                }
            }

            bool hasUrl = !string.IsNullOrWhiteSpace(request.ApiUrl);
            if ((provider == SmsProvider.Http && !hasUrl)
                || (hasUrl && !(Uri.TryCreate(request.ApiUrl!.Trim(), UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))))
            {
                throw new BusinessException("ApiUrl không hợp lệ.");
            }

            return provider;
        }
    }

    public class UpdateSmsGatewayConfigCommand : SmsGatewayConfigCommandFields, IRequest<bool>
    {
        public Guid Id { get; set; }
    }

    public class UpdateSmsGatewayConfigCommandHandler : IRequestHandler<UpdateSmsGatewayConfigCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly ISecretProtector _protector;
        public UpdateSmsGatewayConfigCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, ISecretProtector protector)
        {
            _context = context;
            _currentUser = currentUser;
            _protector = protector;
        }

        public async Task<bool> Handle(UpdateSmsGatewayConfigCommand request, CancellationToken cancellationToken)
        {
            SmsGatewayConfigEntity? entity = await _context.SmsGatewayConfigEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            if (entity == null)
            {
                return false;
            }

            entity.Provider = CreateSmsGatewayConfigCommandHandler.Validate(request, entity);
            entity.ApiUrl = request.ApiUrl?.Trim() ?? string.Empty;
            entity.ApiKey = _protector.Resolve(request.ApiKey, entity.ApiKey)!;
            entity.SecretKey = _protector.Resolve(request.SecretKey, entity.SecretKey);
            entity.SenderId = string.IsNullOrWhiteSpace(request.SenderId) ? null : request.SenderId.Trim();
            entity.IsActive = request.IsActive ?? entity.IsActive;
            entity.Note = request.Note;
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = _currentUser.UserId;
            _ = await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
    }

    public class DeleteSmsGatewayConfigCommand : SettingsIdRequest, IRequest<bool> { }

    public class DeleteSmsGatewayConfigCommandHandler : IRequestHandler<DeleteSmsGatewayConfigCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        public DeleteSmsGatewayConfigCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        public async Task<bool> Handle(DeleteSmsGatewayConfigCommand request, CancellationToken cancellationToken)
        {
            SmsGatewayConfigEntity? entity = await _context.SmsGatewayConfigEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            if (entity == null)
            {
                return false;
            }

            entity.IsDeleted = true;
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = _currentUser.UserId;
            _ = await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
    }

    public class SendSmsTestCommand : SmsSendTestRequest, IRequest<string> { }

    public class SendSmsTestCommandHandler : IRequestHandler<SendSmsTestCommand, string>
    {
        private readonly IApplicationDbContext _context;
        private readonly ISmsSender _sender;

        public SendSmsTestCommandHandler(IApplicationDbContext context, ISmsSender sender)
        {
            _context = context;
            _sender = sender;
        }

        public async Task<string> Handle(SendSmsTestCommand request, CancellationToken cancellationToken)
        {
            SmsGatewayConfigEntity? config = request.ConfigId.HasValue && request.ConfigId != Guid.Empty
                ? await _context.SmsGatewayConfigEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == request.ConfigId && !x.IsDeleted, cancellationToken)
                : await _context.SmsGatewayConfigEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.IsActive)
                    .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
                    .FirstOrDefaultAsync(cancellationToken);
            if (config == null)
            {
                throw new BusinessException("Chưa có cấu hình SMS đang bật.");
            }

            if (string.IsNullOrWhiteSpace(request.PhoneNumber))
            {
                throw new BusinessException("Vui lòng nhập số điện thoại nhận tin thử.");
            }

            string message = string.IsNullOrWhiteSpace(request.Message) ? "THOHO HRM: tin nhan thu" : request.Message.Trim();
            string id = await _sender.SendAsync(config, request.PhoneNumber.Trim(), message, cancellationToken);
            return $"Đã gửi tin thử tới {request.PhoneNumber.Trim()} (mã tin: {id}).";
        }
    }
}

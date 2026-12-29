using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Settings;
using HrmApi.Domain.Entities.Settings;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Integrations
{
    public class GetZaloOaConfigsPagedQuery : SettingsPagedQuery, IRequest<PagedResult<ZaloOaConfigDto>> { }

    public class GetZaloOaConfigsPagedQueryHandler : IRequestHandler<GetZaloOaConfigsPagedQuery, PagedResult<ZaloOaConfigDto>>
    {
        private readonly IApplicationDbContext _context;
        private readonly ISecretProtector _protector;
        public GetZaloOaConfigsPagedQueryHandler(IApplicationDbContext context, ISecretProtector protector)
        {
            _context = context;
            _protector = protector;
        }

        public async Task<PagedResult<ZaloOaConfigDto>> Handle(GetZaloOaConfigsPagedQuery request, CancellationToken cancellationToken)
        {
            IQueryable<ZaloOaConfigEntity> query = _context.ZaloOaConfigEntities.AsNoTracking().Where(x => !x.IsDeleted);
            if (request.IsActive.HasValue)
            {
                query = query.Where(x => x.IsActive == request.IsActive);
            }

            if (!string.IsNullOrWhiteSpace(request.Search))
            {
                string s = request.Search.Trim().ToLower();
                query = query.Where(x => x.OaId.ToLower().Contains(s) || x.AppId.ToLower().Contains(s));
            }

            int pageIndex = request.PageIndex < 1 ? 1 : request.PageIndex;
            int pageSize = request.PageSize < 1 ? 20 : request.PageSize;
            int total = await query.CountAsync(cancellationToken);
            List<ZaloOaConfigEntity> rows = await query.OrderByDescending(x => x.IsActive).ThenBy(x => x.OaId)
                .Skip((pageIndex - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
            return new PagedResult<ZaloOaConfigDto>(rows.Select(x => ToDto(x, _protector)).ToList(), total, pageIndex, pageSize);
        }

        internal static ZaloOaConfigDto ToDto(ZaloOaConfigEntity e, ISecretProtector protector)
        {
            return new()
            {
                Id = e.Id,
                OaId = e.OaId,
                AppId = e.AppId,
                SecretKey = protector.Mask(e.SecretKey) ?? string.Empty,
                AccessToken = protector.Mask(e.AccessToken),
                RefreshToken = protector.Mask(e.RefreshToken),
                AccessTokenExpiresAt = e.AccessTokenExpiresAt,
                IsActive = e.IsActive,
                Note = e.Note,
                CreatedAt = e.CreatedAt,
                UpdatedAt = e.UpdatedAt,
            };
        }
    }

    public class GetZaloOaConfigByIdQuery : SettingsIdRequest, IRequest<ZaloOaConfigDto?> { }

    public class GetZaloOaConfigByIdQueryHandler : IRequestHandler<GetZaloOaConfigByIdQuery, ZaloOaConfigDto?>
    {
        private readonly IApplicationDbContext _context;
        private readonly ISecretProtector _protector;
        public GetZaloOaConfigByIdQueryHandler(IApplicationDbContext context, ISecretProtector protector)
        {
            _context = context;
            _protector = protector;
        }

        public async Task<ZaloOaConfigDto?> Handle(GetZaloOaConfigByIdQuery request, CancellationToken cancellationToken)
        {
            ZaloOaConfigEntity? e = await _context.ZaloOaConfigEntities.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            return e == null ? null : GetZaloOaConfigsPagedQueryHandler.ToDto(e, _protector);
        }
    }

    public class CreateZaloOaConfigCommand : ZaloOaConfigCommandFields, IRequest<Guid> { }

    public class CreateZaloOaConfigCommandHandler : IRequestHandler<CreateZaloOaConfigCommand, Guid>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly ISecretProtector _protector;
        public CreateZaloOaConfigCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, ISecretProtector protector)
        {
            _context = context;
            _currentUser = currentUser;
            _protector = protector;
        }

        public async Task<Guid> Handle(CreateZaloOaConfigCommand request, CancellationToken cancellationToken)
        {
            Validate(request, null);
            ZaloOaConfigEntity entity = new()
            {
                OaId = request.OaId!.Trim(),
                AppId = request.AppId!.Trim(),
                SecretKey = _protector.Resolve(request.SecretKey, null)!,
                AccessToken = _protector.Resolve(request.AccessToken, null),
                RefreshToken = _protector.Resolve(request.RefreshToken, null),
                IsActive = request.IsActive ?? true,
                Note = request.Note,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _currentUser.UserId ?? Guid.Empty,
            };
            _ = _context.ZaloOaConfigEntities.Add(entity);
            _ = await _context.SaveChangesAsync(cancellationToken);
            return entity.Id;
        }

        internal static void Validate(ZaloOaConfigCommandFields request, ZaloOaConfigEntity? current)
        {
            if (string.IsNullOrWhiteSpace(request.OaId))
            {
                throw new BusinessException("OaId là bắt buộc.");
            }

            if (string.IsNullOrWhiteSpace(request.AppId))
            {
                throw new BusinessException("AppId là bắt buộc.");
            }

            if (string.IsNullOrWhiteSpace(request.SecretKey) && string.IsNullOrEmpty(current?.SecretKey))
            {
                throw new BusinessException("SecretKey là bắt buộc.");
            }

            if (string.IsNullOrWhiteSpace(request.RefreshToken) && string.IsNullOrEmpty(current?.RefreshToken))
            {
                throw new BusinessException("RefreshToken là bắt buộc vì access token của Zalo hết hạn sau khoảng một ngày.");
            }
        }
    }

    public class UpdateZaloOaConfigCommand : ZaloOaConfigCommandFields, IRequest<bool>
    {
        public Guid Id { get; set; }
    }

    public class UpdateZaloOaConfigCommandHandler : IRequestHandler<UpdateZaloOaConfigCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly ISecretProtector _protector;
        public UpdateZaloOaConfigCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, ISecretProtector protector)
        {
            _context = context;
            _currentUser = currentUser;
            _protector = protector;
        }

        public async Task<bool> Handle(UpdateZaloOaConfigCommand request, CancellationToken cancellationToken)
        {
            ZaloOaConfigEntity? entity = await _context.ZaloOaConfigEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            if (entity == null)
            {
                return false;
            }

            CreateZaloOaConfigCommandHandler.Validate(request, entity);
            entity.OaId = request.OaId!.Trim();
            entity.AppId = request.AppId!.Trim();
            entity.SecretKey = _protector.Resolve(request.SecretKey, entity.SecretKey)!;
            string? oldAccessToken = entity.AccessToken;
            entity.AccessToken = _protector.Resolve(request.AccessToken, entity.AccessToken);
            if (entity.AccessToken != oldAccessToken)
            {
                entity.AccessTokenExpiresAt = null;
            }

            entity.RefreshToken = _protector.Resolve(request.RefreshToken, entity.RefreshToken);
            entity.IsActive = request.IsActive ?? entity.IsActive;
            entity.Note = request.Note;
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = _currentUser.UserId;
            _ = await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
    }

    public class DeleteZaloOaConfigCommand : SettingsIdRequest, IRequest<bool> { }

    public class DeleteZaloOaConfigCommandHandler : IRequestHandler<DeleteZaloOaConfigCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        public DeleteZaloOaConfigCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        public async Task<bool> Handle(DeleteZaloOaConfigCommand request, CancellationToken cancellationToken)
        {
            ZaloOaConfigEntity? entity = await _context.ZaloOaConfigEntities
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

    public class SendZaloTestCommand : ZaloSendTestRequest, IRequest<string> { }

    public class SendZaloTestCommandHandler : IRequestHandler<SendZaloTestCommand, string>
    {
        private readonly IApplicationDbContext _context;
        private readonly IZaloSender _sender;

        public SendZaloTestCommandHandler(IApplicationDbContext context, IZaloSender sender)
        {
            _context = context;
            _sender = sender;
        }

        public async Task<string> Handle(SendZaloTestCommand request, CancellationToken cancellationToken)
        {
            ZaloOaConfigEntity? config = request.ConfigId.HasValue && request.ConfigId != Guid.Empty
                ? await _context.ZaloOaConfigEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == request.ConfigId && !x.IsDeleted, cancellationToken)
                : await _context.ZaloOaConfigEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.IsActive)
                    .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
                    .FirstOrDefaultAsync(cancellationToken);
            if (config == null)
            {
                throw new BusinessException("Chưa có cấu hình Zalo OA đang bật.");
            }

            if (string.IsNullOrWhiteSpace(request.PhoneNumber) || string.IsNullOrWhiteSpace(request.TemplateId))
            {
                throw new BusinessException("Vui lòng nhập số điện thoại và mã mẫu ZNS đã được Zalo duyệt.");
            }

            string id = await _sender.SendAsync(
                config.Id, request.PhoneNumber.Trim(), request.TemplateId.Trim(), request.TemplateData ?? [], cancellationToken);
            return $"Đã gửi tin Zalo thử tới {request.PhoneNumber.Trim()} (mã tin: {id}).";
        }
    }
}

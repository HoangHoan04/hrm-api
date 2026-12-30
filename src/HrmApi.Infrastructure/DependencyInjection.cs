using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.Auth;
using HrmApi.Application.Features.Core;
using HrmApi.Infrastructure.Persistence;
using HrmApi.Infrastructure.Security;
using HrmApi.Infrastructure.Services;
using HrmApi.Infrastructure.Services.Messaging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace HrmApi.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
        {
            var npgsqlBuilder = NpgsqlConnectionFactory.Build(configuration.GetConnectionString("DefaultConnection"));

            services.AddDbContext<ApplicationDbContext>(options =>
            {
                options.UseNpgsql(npgsqlBuilder.ConnectionString, builder =>
                {
                    builder.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);
                    builder.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                    builder.EnableRetryOnFailure(
                        maxRetryCount: 5,
                        maxRetryDelay: TimeSpan.FromSeconds(10),
                        errorCodesToAdd: null);
                });
                options.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            });

            services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ApplicationDbContext>());
            services.AddScoped<Microsoft.AspNetCore.Identity.IPasswordHasher<HrmApi.Domain.Entities.Permission.UserEntity>, Microsoft.AspNetCore.Identity.PasswordHasher<HrmApi.Domain.Entities.Permission.UserEntity>>();
            services.AddScoped<IPasswordHasherService, PasswordHasherService>();
            services.AddSingleton<IAccessTokenService, JwtTokenService>();
            services.AddScoped<IEmailService, EmailService>();
            services.AddSingleton<IPayslipPdfRenderer, PayslipPdfRenderer>();
            services.AddScoped<HrmApi.Application.Features.Salaries.PayslipBuilder>();
            services.AddScoped<INotificationService, NotificationService>();
            services.AddScoped<ISoftDeletePurger, SoftDeletePurger>();
            services.AddHttpClient(nameof(UploadFileService));
            services.AddScoped<IUploadFileService, UploadFileService>();

            services.AddSingleton<ISecretProtector, AesSecretProtector>();
            services.AddSingleton<ISsoIdentityProvider, SsoIdentityProvider>();
            services.AddSingleton<IDocumentPdfRenderer, DocumentPdfRenderer>();
            services.AddHttpClient<HrmApi.Application.Features.EContracts.IEContractClient, EContractClient>(client => client.Timeout = TimeSpan.FromSeconds(60));
            services.AddHttpClient<ISmsSender, SmsSender>(client => client.Timeout = TimeSpan.FromSeconds(20));
            services.AddHttpClient<IZaloSender, ZaloSender>(client => client.Timeout = TimeSpan.FromSeconds(20));
            services.AddHttpClient(OutboxDispatcher.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(20))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            services.AddScoped<IOutboxDispatcher, OutboxDispatcher>();

            services.AddSingleton(configuration.GetSection("Core").Get<CoreOptions>() ?? new CoreOptions());
            services.AddHttpClient(CoreClient.HttpClient, client => client.Timeout = TimeSpan.FromSeconds(10));
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<ICoreClient, CoreClient>();
            services.AddScoped<IReadOnlySql, ReadOnlySql>();
            services.AddScoped<NotificationFanout>();
            // Tài khoản đăng nhập được tạo trực tiếp trong DB HRM (không còn gọi sang AuthApi/cổng SSO).
            services.AddScoped<IAuthProvisioningService, LocalAuthProvisioningService>();

            // JWT do chính HrmApi phát hành (AuthController) — ký HMAC bằng JwtSettings:Secret.
            var jwtSecret = configuration["JwtSettings:Secret"]
                ?? throw new InvalidOperationException("Chưa cấu hình JwtSettings:Secret (xem README).");
            var symmetricKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret));

            var issuer = configuration["JwtSettings:Issuer"] ?? JwtDefaults.Issuer;
            var audience = configuration["JwtSettings:Audience"] ?? JwtDefaults.Audience;

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = false;
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = symmetricKey,
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];
                        var path = context.HttpContext.Request.Path;
                        if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                        {
                            context.Token = accessToken;
                        }
                        return Task.CompletedTask;
                    },
                    // Token sống nhiều giờ, nên khóa tài khoản hoặc hủy phiên phải có hiệu lực ngay ở lần gọi kế tiếp
                    OnTokenValidated = async context =>
                    {
                        var db = context.HttpContext.RequestServices.GetRequiredService<IApplicationDbContext>();
                        var user = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                        var session = context.Principal?.FindFirst(JwtRegisteredClaimNames.Sid)?.Value ?? context.Principal?.FindFirst(ClaimTypes.Sid)?.Value;
                        if (!Guid.TryParse(user, out var userId) || !Guid.TryParse(session, out var sessionId)
                            || !await SessionService.IsAliveAsync(db, userId, sessionId, context.HttpContext.RequestAborted))
                        {
                            context.Fail("Phiên đăng nhập đã bị hủy.");
                        }
                    },
                };
            });

            return services;
        }
    }

    /// <summary>
    /// Issuer/Audience mặc định cho JWT khi appsettings không cấu hình. Khóa ký không có giá trị mặc định.
    /// </summary>
    public static class JwtDefaults
    {
        public const string Issuer = "HrmApi";
        public const string Audience = "HrmAdmin";
    }
}

using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Services;
using HrmApi.Application.Features.Auth;
using HrmApi.Application.Features.Core;
using HrmApi.Application.Features.External;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace HrmApi.Application
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddApplicationServices(this IServiceCollection services)
        {
            _ = services.AddMediatR(cfg =>
            {
                _ = cfg.RegisterServicesFromAssembly(Assembly.GetExecutingAssembly());
            });

            _ = services.AddMemoryCache();
            _ = services.AddSingleton<IPermissionCache, MemoryPermissionCache>();
            _ = services.AddSingleton<IIpAllowlistCache, MemoryIpAllowlistCache>();

            _ = services.AddScoped<IActionLogService, HrmApi.Application.Services.ActionLogService>();
            _ = services.AddScoped<IAttendanceRuleService, AttendanceRuleService>();
            _ = services.AddScoped<IAuthContextService, AuthContextService>();
            _ = services.AddScoped<IDataScopeService, DataScopeService>();
            _ = services.AddScoped<IWorkflowEngine, WorkflowEngine>();
            _ = services.AddScoped<IWebhookDeliveryService, WebhookDeliveryService>();

            _ = services.AddScoped<AuthUserStore>();
            _ = services.AddScoped<SessionService>();
            _ = services.AddScoped<SsoService>();
            _ = services.AddScoped<PasswordService>();
            _ = services.AddScoped<TwoFactorService>();
            _ = services.AddScoped<ProfileService>();

            _ = services.AddScoped<ExternalQueries>();
            _ = services.AddScoped<HrmApi.Application.Features.EContracts.EContractService>();
            _ = services.AddScoped<HrmApi.Application.Features.Processes.EmployeeProcessService>();

            _ = services.AddScoped<HrmApi.Application.Features.VariablePay.SalaryFormulaService>();
            _ = services.AddScoped<HrmApi.Application.Features.VariablePay.PieceWorkService>();

            _ = services.AddScoped<HrmApi.Application.Features.ShiftPlans.ShiftPlanService>();
            _ = services.AddScoped<HrmApi.Application.Features.ShiftPlans.ShiftSwapService>();
            _ = services.AddScoped<HrmApi.Application.Features.MobileTimekeeping.PunchGuard>();
            _ = services.AddScoped<HrmApi.Application.Features.Expenses.ExpenseService>();

            _ = services.AddSingleton<CustomFieldCache>();
            _ = services.AddScoped<CustomFieldService>();
            _ = services.AddScoped<CoreLoginService>();
            _ = services.AddScoped<CoreUserService>();
            _ = services.AddScoped<CoreApprovalService>();
            _ = services.AddScoped<CoreModuleService>();
            _ = services.AddScoped<CoreDatasetService>();
            _ = services.AddScoped<CorePrivacyService>();
            _ = services.AddScoped<CoreLinkService>();
            _ = services.AddScoped<CoreDirectoryService>();

            return services;
        }
    }
}

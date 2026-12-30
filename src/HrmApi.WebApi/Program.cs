using System.Text.Json.Serialization;
using HrmApi.Application;
using HrmApi.Infrastructure;
using HrmApi.Infrastructure.Persistence;
using HrmApi.WebApi.Authorization;
using HrmApi.WebApi.Background;
using HrmApi.WebApi.Configuration;
using HrmApi.WebApi.Middleware;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

RequiredSecrets.EnsureConfigured(builder.Configuration);

builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddPermissionAuthorization();
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);
builder.Services.AddHostedService<HrmPeriodicJobsService>();
builder.Services.AddHostedService<OutboxWorker>();
builder.Services.AddHostedService<ReminderWorker>();
builder.Services.AddHostedService<CoreWorker>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();
builder.Services.AddScoped<HrmApi.Application.Common.Interfaces.ICurrentUserService, HrmApi.WebApi.Services.CurrentUserService>();

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 104857600;
});
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 104857600;
});

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddSignalR();
builder.Services.AddSingleton<HrmApi.Application.Common.Interfaces.INotificationRealtimeService, HrmApi.WebApi.Services.NotificationRealtimeService>();

builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();

const string CorsPolicy = "WebClients";
builder.Services.AddCors(options => options.AddPolicy(CorsPolicy, policy => policy
    .WithOrigins(builder.Configuration.GetSection("CorsSettings:AllowedOrigins").Get<string[]>() ?? [])
    .AllowAnyMethod()
    .AllowAnyHeader()
    .AllowCredentials()));

WebApplication app = builder.Build();

using (IServiceScope scope = app.Services.CreateScope())
{
    IServiceProvider services = scope.ServiceProvider;
    ILogger<Program> logger = services.GetRequiredService<ILogger<Program>>();
    try
    {
        await DatabaseBootstrap.EnsureUtf8DatabaseAsync(app.Configuration, logger);

        ApplicationDbContext context = services.GetRequiredService<ApplicationDbContext>();
        await context.Database.MigrateAsync();
        await AdminPasswordBootstrap.ApplyAsync(context, app.Configuration, logger);
        await RolePermissionBootstrap.ApplyAsync(context, logger);
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "Database bootstrap or migration failed.");
        throw;
    }
}

// Mặc định chỉ bật ở môi trường Development; đặt Swagger:Enabled để ghi đè.
if (app.Configuration.GetValue("Swagger:Enabled", app.Environment.IsDevelopment()))
{
    _ = app.UseSwagger();
    _ = app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "THOHO HRM API v1");
        options.RoutePrefix = "swagger";
    });
}

app.UseExceptionHandler();
app.UseCors(CorsPolicy);

app.UseMiddleware<IpAllowlistMiddleware>();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<HrmApi.WebApi.Hubs.NotificationHub>("/hubs/notifications");
app.Run();

public partial class Program;

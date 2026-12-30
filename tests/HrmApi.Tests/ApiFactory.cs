using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Permission;
using HrmApi.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace HrmApi.Tests;

/// <summary>Chạy API thật trên một CSDL PostgreSQL tạm, xóa khi xong. Máy chủ lấy từ biến TEST_DB_SERVER.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminPassword = "Admin@Test123";
    public const string UserPassword = "Nhanvien@456";
    public FakeInternet Internet { get; } = new();
    private readonly string _database = $"hrm_test_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var server = Environment.GetEnvironmentVariable("TEST_DB_SERVER") ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres";
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"{server};Database={_database};Encoding=UTF8");
        builder.UseSetting("JwtSettings:Secret", "khoa-chi-dung-cho-kiem-thu-0123456789");
        builder.UseSetting("AuthSettings:DefaultEmployeePassword", "Nhanvien@123");
        builder.UseSetting("Seed:Admin:Password", AdminPassword);
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Outbox:Enabled", "false");
        builder.UseSetting("Authentication:Google:Enabled", "true");
        builder.UseSetting("Authentication:Google:ClientId", FakeInternet.ClientId);
        builder.UseSetting("Authentication:Google:ClientSecret", "bi-mat");

        // Mọi HttpClient của ứng dụng đều đi vào Internet giả, bài kiểm thử không gọi ra ngoài
        builder.ConfigureTestServices(services => services.ConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = Internet)));
    }

    public Task InitializeAsync()
    {
        _ = Server;
        return Task.CompletedTask;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await WithDbAsync(db => db.Database.EnsureDeletedAsync());
        await base.DisposeAsync();
    }

    public async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    /// <summary>Gửi hết tin đến hạn trong hàng đợi.</summary>
    public async Task DispatchAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOutboxDispatcher>().DispatchDueAsync();
    }

    /// <summary>Tạo một tài khoản nhân viên không gắn hồ sơ, trả về tên đăng nhập.</summary>
    public Task<string> CreateAccountAsync(string? email = null) => WithDbAsync(async db =>
    {
        UserEntity user = new() { Username = $"u{Guid.NewGuid():N}"[..14], Email = email };
        user.PasswordHash = new PasswordHasher<UserEntity>().HashPassword(user, UserPassword);
        db.UserEntities.Add(user);
        await db.SaveChangesAsync();
        return user.Username;
    });

    public async Task<HttpClient> LoginAsync(string username = "admin", string password = AdminPassword)
    {
        var client = CreateClient();
        var login = await client.PostJsonAsync("/api/v1/auth/login", new { username, password });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}

internal static class HttpExtensions
{
    public static async Task<JsonElement> PostJsonAsync(this HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }
}

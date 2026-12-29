using Microsoft.Extensions.Configuration;

namespace HrmApi.Infrastructure.Persistence
{
    internal static class DesignTimeConfiguration
    {
        public static IConfiguration Build()
        {
            var webApiPath = ResolveWebApiPath();
            return new ConfigurationBuilder()
                .SetBasePath(webApiPath)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
                .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: false)
                .AddUserSecrets(typeof(DesignTimeConfiguration).Assembly, optional: true)
                .AddEnvironmentVariables()
                .Build();
        }

        public static string ResolveWebApiPath()
        {
            var currentDirectory = Directory.GetCurrentDirectory();
            var candidates = new[]
            {
                currentDirectory,
                Path.Combine(currentDirectory, "src", "HrmApi.WebApi"),
                Path.Combine(currentDirectory, "HrmApi.WebApi"),
                Path.GetFullPath(Path.Combine(currentDirectory, "..", "HrmApi.WebApi")),
                Path.GetFullPath(Path.Combine(currentDirectory, "..", "..", "HrmApi.WebApi")),
            };

            foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (File.Exists(Path.Combine(candidate, "appsettings.json")))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException(
                "Could not find src/HrmApi.WebApi/appsettings.json. " +
                "Run dotnet ef from the repository root or specify --startup-project src/HrmApi.WebApi.");
        }
    }
}

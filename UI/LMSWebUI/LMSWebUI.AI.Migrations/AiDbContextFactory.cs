using LMSWebUI.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace LMSWebUI.AI.Migrations
{
    public sealed class AiDbContextFactory : IDesignTimeDbContextFactory<AiDbContext>
    {
        public AiDbContext CreateDbContext(string[] args)
        {
            var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                ?? Environments.Production;

            var basePath = ResolveConfigurationBasePath();
            var configurationBuilder = new ConfigurationBuilder()
                .SetBasePath(basePath)
                .AddJsonFile("appsettings.json", optional: true)
                .AddJsonFile($"appsettings.{environmentName}.json", optional: true);

            var configuration = configurationBuilder
                .AddEnvironmentVariables()
                .Build();

            var connectionString = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:DefaultConnection is required for AI EF design-time operations.");
            }

            var optionsBuilder = new DbContextOptionsBuilder<AiDbContext>();
            optionsBuilder.UseSqlServer(
                connectionString,
                sqlServerOptions => sqlServerOptions
                    .MigrationsAssembly("LMSWebUI.AI.Migrations")
                    .MigrationsHistoryTable("__EFMigrationsHistory_Ai", "dbo"));

            return new AiDbContext(optionsBuilder.Options);
        }

        private static string ResolveConfigurationBasePath()
        {
            var currentDirectory = Directory.GetCurrentDirectory();
            if (File.Exists(Path.Combine(currentDirectory, "appsettings.json")))
            {
                return currentDirectory;
            }

            var applicationProjectPath = Path.GetFullPath(
                Path.Combine(currentDirectory, "..", "LMSWebUI"));
            if (File.Exists(Path.Combine(applicationProjectPath, "appsettings.json")))
            {
                return applicationProjectPath;
            }

            return currentDirectory;
        }
    }
}

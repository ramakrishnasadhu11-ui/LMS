using System;
using System.IO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using LMS.Master.BusinessSerive.Data;

namespace LMS.Master.BusinessSerive
{
    public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<MasterDbContext>
    {
        public MasterDbContext CreateDbContext(string[] args)
        {
            var environment = Environment.GetEnvironmentVariable(WebHostDefaults.EnvironmentKey)
                ?? Environments.Production;
            var configuration = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
                .AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false)
                .AddEnvironmentVariables()
                .Build();
            var connectionString = configuration.GetConnectionString("MasterDb");

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "Connection string 'ConnectionStrings:MasterDb' is missing from appsettings.json, the environment-specific configuration, or environment variables.");
            }

            var options = new DbContextOptionsBuilder<MasterDbContext>();
            options.UseSqlServer(connectionString);
            return new MasterDbContext(options.Options);
        }
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using FarmMonitoring.Infrastructure.BackgroundJobs;

namespace FarmMonitoring.Infrastructure.Persistence;

// EF tooling does not start the web host or trigger development account seeding.
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var explicitEnvironment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        if (SmtpEmailSender.IsTestProcess(null) || string.Equals(explicitEnvironment, "Testing", StringComparison.OrdinalIgnoreCase))
        {
            var test = new DatabaseOptions { ConnectionString = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ?? "" };
            if (!test.IsTestConnection(cluster: true))
                throw new InvalidOperationException("EF testing requires TEST_POSTGRES_CONNECTION from the isolated PostgreSQL runner.");
            return Create(test.ConnectionString);
        }
        var directory = EnvironmentFile.FindApiDirectory();
        var local = EnvironmentFile.Read(directory);
        var environment = explicitEnvironment
            ?? local.GetValueOrDefault("DOTNET_ENVIRONMENT") ?? local.GetValueOrDefault("ASPNETCORE_ENVIRONMENT") ?? "Production";
        var configuration = new ConfigurationBuilder();
        if (directory is not null)
            configuration.SetBasePath(directory)
                .AddJsonFile("appsettings.json", optional: true)
                .AddJsonFile($"appsettings.{environment}.json", optional: true);
        if (environment == "Development")
            // Matches UserSecretsId in FarmMonitoring.Api.csproj without starting the web host.
            configuration.AddUserSecrets("FarmMonitoring-Api-Development");
        configuration.AddInMemoryCollection(local).AddEnvironmentVariables();
        var connection = configuration.Build().GetConnectionString("DefaultConnection");
        if (!new DatabaseOptions { ConnectionString = connection ?? "" }.IsValid())
            throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection with Host and Database in the backend .env file, FarmMonitoring.Api/appsettings.json, environment-specific settings, Development user secrets, or ConnectionStrings__DefaultConnection before running EF tooling.");
        return Create(connection!);
    }

    private static AppDbContext Create(string connection) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
}

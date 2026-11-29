using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace FarmMonitoring.Infrastructure.Persistence;

// EF tooling does not start the web host or trigger development account seeding.
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var directory = EnvironmentFile.FindApiDirectory();
        var local = EnvironmentFile.Read(directory);
        var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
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
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
    }
}

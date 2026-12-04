using System.Security.Cryptography;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.IntegrationTests;

// Changing the current directory is process-wide. Keep the isolated checkout away from parallel hosts.
[CollectionDefinition("Isolated runtime configuration", DisableParallelization = true)]
public sealed class RuntimeConfigurationCollection;

[Collection("Isolated runtime configuration")]
public sealed class EnvironmentStartupTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "farm-startup-" + Guid.NewGuid().ToString("N"));
    private readonly string originalDirectory = Directory.GetCurrentDirectory();
    private readonly Dictionary<string, string?> previous = new();
    private readonly string signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public EnvironmentStartupTests()
    {
        var api = Directory.CreateDirectory(Path.Combine(root, "src", "FarmMonitoring.Api"));
        File.WriteAllText(Path.Combine(api.FullName, "FarmMonitoring.Api.csproj"), "<Project />");
        // WebApplicationFactory locates the actual API content root from this generated manifest in the working directory.
        const string manifest = "MvcTestingAppManifest.json";
        File.Copy(Path.Combine(AppContext.BaseDirectory, manifest), Path.Combine(api.FullName, manifest));
        Directory.SetCurrentDirectory(api.FullName);
        foreach (var key in new[] { "Jwt__SecretKey", "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT" })
        {
            previous[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, null);
        }
        File.WriteAllText(Path.Combine(root, ".env"), $"""
            ASPNETCORE_ENVIRONMENT=Development
            ConnectionStrings__DefaultConnection=Host=localhost;Database=config_test_unused
            Jwt__SecretKey={signingKey}
            PayOS__ClientId=fixture
            PayOS__ApiKey=fixture
            PayOS__ChecksumKey=fixture
            PayOS__ReturnUrl=https://example.test/return
            PayOS__CancelUrl=https://example.test/cancel
            Email__WorkerEnabled=false
            MaintenanceScheduler__Enabled=false
            RentalExpiration__Enabled=false
            Monitoring__Enabled=false
            """);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Host_uses_file_credentials_and_honors_production_overrides(bool provideProcessKey)
    {
        var expected = signingKey;
        if (provideProcessKey)
        {
            expected = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            Environment.SetEnvironmentVariable("Jwt__SecretKey", expected);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Production");
        }
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment(provideProcessKey ? "Production" : "Development"));
        var services = factory.Services;
        Assert.Equal(provideProcessKey ? "Production" : "Development", services.GetRequiredService<IHostEnvironment>().EnvironmentName);
        Assert.Equal(expected, services.GetRequiredService<IOptions<JwtOptions>>().Value.SecretKey);
        Assert.True(services.GetRequiredService<IPayOsClient>().IsConfigured);
    }

    public void Dispose()
    {
        Directory.SetCurrentDirectory(originalDirectory);
        foreach (var pair in previous) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        Directory.Delete(root, recursive: true);
    }
}

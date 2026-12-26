using System.Security.Cryptography;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.Authentication;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using Microsoft.Extensions.Configuration;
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
        foreach (var key in new[] { "Jwt__SecretKey", "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT",
            "SMARTFARM_TEST_SMTP_PORT", "Email__Enabled", "Email__Host", "Email__Username", "Email__Password",
            "PayOS__ClientId", "PayOS__ApiKey", "PayOS__ChecksumKey" })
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
            Email__Enabled=true
            Email__WorkerEnabled=true
            Email__Host=smtp.gmail.com
            Email__Username=fixture@example.test
            Email__Password=fixture
            MaintenanceScheduler__Enabled=false
            RentalExpiration__Enabled=false
            Monitoring__Enabled=false
            """);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Test_host_honors_signing_key_overrides_and_ignores_external_transports(bool provideProcessKey)
    {
        var expected = signingKey;
        if (provideProcessKey)
        {
            expected = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            Environment.SetEnvironmentVariable("Jwt__SecretKey", expected);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Production");
            Environment.SetEnvironmentVariable("PayOS__ClientId", "fixture-env-client");
            Environment.SetEnvironmentVariable("PayOS__ApiKey", "fixture-env-key");
            Environment.SetEnvironmentVariable("PayOS__ChecksumKey", "fixture-env-checksum");
        }
        Environment.SetEnvironmentVariable("Email__Enabled", "true");
        Environment.SetEnvironmentVariable("Email__Host", "smtp.gmail.com");
        Environment.SetEnvironmentVariable("Email__Username", "fixture@example.test");
        Environment.SetEnvironmentVariable("Email__Password", "fixture");
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.SkipDriverPublication();
            host.UseEnvironment(provideProcessKey ? "Production" : "Development");
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=127.0.0.1;Port=1;Database=farm_auth_tests_start_unused;Username=auth_test"
            }));
        });
        var services = factory.Services;
        Assert.Equal(provideProcessKey ? "Production" : "Development", services.GetRequiredService<IHostEnvironment>().EnvironmentName);
        Assert.Equal(expected, services.GetRequiredService<IOptions<JwtOptions>>().Value.SecretKey);
        Assert.False(services.GetRequiredService<IPayOsClient>().IsConfigured);
        var payments = services.GetRequiredService<IOptions<PayOsSettings>>().Value;
        Assert.Empty(payments.ClientId);
        Assert.Empty(payments.ApiKey);
        Assert.Empty(payments.ChecksumKey);
        var smtp = services.GetRequiredService<IOptions<SmtpOptions>>().Value;
        Assert.False(smtp.Enabled);
        Assert.Equal("127.0.0.1", smtp.Host);
        Assert.Empty(smtp.Username!);
        Assert.Empty(smtp.Password!);
    }

    public void Dispose()
    {
        Directory.SetCurrentDirectory(originalDirectory);
        foreach (var pair in previous) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        Directory.Delete(root, recursive: true);
    }
}

using System.Security.Cryptography;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.UnitTests;

[Collection("Design-time configuration")]
public sealed class EnvironmentFileTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "farm-env-" + Guid.NewGuid().ToString("N"));

    private ConfigurationManager Load(string contents)
    {
        var api = Directory.CreateDirectory(Path.Combine(root, "src", "FarmMonitoring.Api"));
        File.WriteAllText(Path.Combine(root, ".env"), contents);
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Audience"] = "user-secrets-fallback" });
        configuration.AddEnvironmentVariables();
        EnvironmentFile.AddTo(configuration, EnvironmentFile.Read(api.FullName));
        return configuration;
    }

    [Fact]
    public void Payos_and_jwt_read_their_keys_from_the_backend_file()
    {
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var config = Load($"""
            # local configuration
            Jwt__SecretKey={signingKey}
            Jwt__Issuer=local-api
            Jwt__Audience=
            PayOS__ClientId=fixture
            PayOS__ApiKey="literal=key#suffix"
            PayOS__ChecksumKey=fixture
            PayOS__ReturnUrl=https://example.test/return
            PayOS__CancelUrl=https://example.test/cancel
            """);
        using var services = new ServiceCollection().AddInfrastructure(config).BuildServiceProvider();
        var jwt = services.GetRequiredService<IOptions<JwtOptions>>().Value;
        Assert.Equal("user-secrets-fallback", jwt.Audience);
        Assert.Equal(signingKey, jwt.SecretKey);
        var payOs = services.GetRequiredService<IOptions<PayOsSettings>>().Value;
        Assert.Equal("literal=key#suffix", payOs.ApiKey);
        Assert.True(payOs.IsConfigured);
    }

    [Fact]
    public void Preconfigured_redirect_urls_keep_payments_optional_until_credentials_are_present()
    {
        var config = Load("PayOS__ReturnUrl=https://example.test/return\nPayOS__CancelUrl=https://example.test/cancel");
        using var services = new ServiceCollection().AddInfrastructure(config).BuildServiceProvider();
        Assert.False(services.GetRequiredService<IPayOsClient>().IsConfigured);
    }

    [Fact]
    public async Task Configured_payment_adapter_refuses_network_operations_in_testing()
    {
        var settings = Options.Create(new PayOsSettings
        {
            ClientId = "fixture", ApiKey = "fixture", ChecksumKey = "fixture",
            ReturnUrl = "https://example.test/return", CancelUrl = "https://example.test/cancel"
        });
        var environment = new TestEnvironment();
        var adapter = new PayOsSdkClient(settings, environment: environment);
        Assert.False(adapter.IsConfigured);
        var status = await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.GetPaymentStatusAsync(1, default));
        Assert.Equal("Test payments require a PayOS mock.", status.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.CancelPaymentLinkAsync(1, default));
    }

    [Fact]
    public void Process_environment_wins_over_a_file_entry()
    {
        const string key = "FARM_CONFIGURATION_TEST__Source";
        var previous = Environment.GetEnvironmentVariable(key);
        try
        {
            Environment.SetEnvironmentVariable(key, "production");
            var config = Load(key + "=development");
            Assert.Equal("production", config["FARM_CONFIGURATION_TEST:Source"]);
            Assert.Equal("production", Environment.GetEnvironmentVariable(key));
        }
        finally { Environment.SetEnvironmentVariable(key, previous); }
    }

    [Fact]
    public void Missing_keys_and_invalid_lines_produce_errors_without_values()
    {
        var sentinel = Guid.NewGuid().ToString("N");
        var config = Load("Jwt__Issuer=local\nPayOS__ApiKey=" + sentinel);
        using var services = new ServiceCollection().AddInfrastructure(config).BuildServiceProvider();
        var jwt = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<JwtOptions>>().Value);
        Assert.Contains("Jwt__SecretKey", jwt.Message);
        var payos = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<PayOsSettings>>().Value);
        Assert.Contains("PayOS__ChecksumKey", payos.Message);
        Assert.DoesNotContain(sentinel, payos.ToString());
        var syntax = Assert.Throws<InvalidOperationException>(() => Load("# header\n" + sentinel));
        Assert.Contains("line 2", syntax.Message);
        Assert.DoesNotContain(sentinel, syntax.ToString());
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Testing", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    [InlineData("Demo", false)]
    [InlineData("Development-Lab", false)]
    [InlineData(null, false)]
    public void Installation_ground_access_requires_an_explicitly_supported_environment(string? name, bool expected)
    {
        var host = name is null ? null : new TestEnvironment { EnvironmentName = name };
        Assert.Equal(expected, host.AllowsInstallationGroundTests());
    }

    [Theory]
    [InlineData("Development", "true", true)]
    [InlineData("Development", null, false)]
    [InlineData("Development", "false", false)]
    [InlineData("Development", "invalid", false)]
    [InlineData("Testing", "true", false)]
    [InlineData("Staging", "true", false)]
    [InlineData("Production", "true", false)]
    public void Sample_checkout_requires_explicit_development_scope(string name, string? enabled, bool expected)
    {
        var host = new TestEnvironment { EnvironmentName = name };
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["InstallationSimulation:AcceptanceEnabled"] = enabled
        }).Build();
        Assert.Equal(expected, host.AllowsSampleJob(settings, 1, payment: true));
    }

    [Theory]
    [InlineData("Development", 1, true)]
    [InlineData("Development", 2, true)]
    [InlineData("Development", 3000, true)]
    [InlineData("Development", 0, false)]
    [InlineData("Testing", 1, false)]
    [InlineData("Production", 1, false)]
    [InlineData("Staging", 2, false)]
    public void Samples_ignore_legacy_ids_without_enabling_checkout(string name, int id, bool expected)
    {
        var host = new TestEnvironment { EnvironmentName = name };
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["InstallationSimulation:JobIds"] = "1, 2, 30",
            ["InstallationSimulation:PaymentJobId"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture)
        }).Build();
        Assert.Equal(expected, host.AllowsSampleJob(settings, id));
        Assert.False(host.AllowsSampleJob(settings, id, payment: true));
    }

    [Theory]
    [InlineData("Development", "true", true)]
    [InlineData("Development", "false", false)]
    [InlineData("Development", "invalid", false)]
    [InlineData("Production", "true", false)]
    [InlineData("Staging", "true", false)]
    [InlineData("Testing", "true", false)]
    public void Inventory_sample_never_expands_payment_scope(string name, string flag, bool allowed)
    {
        var host = new TestEnvironment { EnvironmentName = name };
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["InstallationSimulation:Enabled"] = flag,
            ["InstallationSimulation:JobId"] = "1",
            ["InstallationSimulation:PaymentJobId"] = "1"
        }).Build();
        Assert.Equal(allowed, host.AllowsSampleJob(settings, 1));
        Assert.Equal(allowed, host.AllowsSampleJob(settings, 2));
        Assert.False(host.AllowsSampleJob(settings, 0));
        Assert.False(host.AllowsSampleJob(settings, 2, payment: true));
        Assert.False(host.AllowsSampleJob(settings, 1, payment: true));
    }

    [Theory]
    [InlineData("true", null, null, true, false)]
    [InlineData("true", "2", "2", true, true)]
    [InlineData("true", "1", "2", false, false)]
    [InlineData("true", "2", null, false, false)]
    [InlineData("false", "2", "2", false, false)]
    public void Sample_acceptance_respects_source_and_explicit_limits(string enabled, string? job, string? payment,
        bool configuredAllowed, bool inventoryAllowed)
    {
        var host = new TestEnvironment { EnvironmentName = "Development" };
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["InstallationSimulation:Enabled"] = enabled,
            ["InstallationSimulation:AcceptanceEnabled"] = "true",
            ["InstallationSimulation:JobId"] = job,
            ["InstallationSimulation:PaymentJobId"] = payment
        }).Build();
        Assert.Equal(configuredAllowed, host.AllowsSampleJob(settings, 2, payment: true));
        Assert.Equal(inventoryAllowed, host.AllowsSampleJob(settings, 2, payment: true, inventory: true));
    }

    private sealed class TestEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "FarmMonitoring.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}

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
        Assert.Equal("literal=key#suffix", services.GetRequiredService<IOptions<PayOsSettings>>().Value.ApiKey);
        Assert.True(services.GetRequiredService<IPayOsClient>().IsConfigured);
    }

    [Fact]
    public void Preconfigured_redirect_urls_keep_payments_optional_until_credentials_are_present()
    {
        var config = Load("PayOS__ReturnUrl=https://example.test/return\nPayOS__CancelUrl=https://example.test/cancel");
        using var services = new ServiceCollection().AddInfrastructure(config).BuildServiceProvider();
        Assert.False(services.GetRequiredService<IPayOsClient>().IsConfigured);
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
}

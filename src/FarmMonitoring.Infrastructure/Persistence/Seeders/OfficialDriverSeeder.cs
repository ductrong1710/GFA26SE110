using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.Persistence;

/// <summary>Publishes only the reviewed physical firmware bundled with this API build.</summary>
public sealed class OfficialDriverSeeder(IServiceScopeFactory scopes, TimeProvider clock, ILogger<OfficialDriverSeeder> logger)
    : IHostedService
{
    internal const string Source = "ESP6288@e39cd204ff004db4505205542e839b47ac6f80b9/nodemcuv2_physical";
    internal const string Hash = "1562c5d678bff2d4c73118af507667ec9bcfff75296ac075f0249478ff13ff63";

    internal static ParsedManifest ReadManifest()
    {
        using var stream = typeof(OfficialDriverSeeder).Assembly.GetManifestResourceStream("SmartFarm.ESP8266.1.3.0.json")
            ?? throw new InvalidOperationException("Missing bundled ESP8266 manifest.");
        using var json = JsonDocument.Parse(stream);
        var manifest = DriverManifestRules.Parse(json.RootElement);
        if (json.RootElement.GetProperty("demoMode").ValueKind != JsonValueKind.False ||
            manifest.BoardType != "ESP8266" || manifest.FirmwareVersion != "1.3.0" || manifest.Hash != Hash)
            throw new InvalidOperationException("Bundled ESP8266 manifest does not match the reviewed physical firmware.");
        return manifest;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Migration tooling and historical fixtures may start the host before the schema is ready.
        var applied = await db.Database.GetAppliedMigrationsAsync(cancellationToken);
        if (!applied.Contains("20261217024051_SystemDriverPublisher"))
        {
            logger.LogWarning("ESP8266 driver publication requires SystemDriverPublisher. Apply migrations and restart the API.");
            return;
        }

        try
        {
            var release = await new DriverCatalogRepository(db).PublishOfficialAsync(clock.GetUtcNow(), cancellationToken);
            logger.LogInformation("ESP8266 firmware {Version} matches catalog release {ReleaseId}.", release.FirmwareVersion, release.Id);
        }
        catch (ConflictException conflict)
        {
            logger.LogWarning("ESP8266 automatic publication blocked by an existing catalog entry. {Reason}", conflict.Message);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

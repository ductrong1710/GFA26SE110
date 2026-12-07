using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class DynamicMeasurementSyncTests(ApiFactory factory)
{
    [Fact]
    public async Task Generic_channels_require_real_instance_binding_and_keep_provenance_on_retry()
    {
        var f = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        string nodeCode, gatewayCode, serialCode; int serialId, setupId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Set<ElectronicRental>().SingleAsync(x => x.Id == f.ElectronicRentalId)).ActivatedAt = DateTimeOffset.UtcNow.AddDays(-1);
            var setup = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
                .SingleAsync(x => x.SensorNodeId == f.ZoneBNodeId);
            serialCode = setup.StockSerial.Device.DeviceCode; serialId = setup.StockSerialId; setupId = setup.Id;
            var node = await db.SensorNodes.SingleAsync(x => x.Id == f.ZoneBNodeId);
            node.SerialNumber = "SHARED-NODE-SERIAL"; nodeCode = node.DeviceCode;
            var channel = await db.SensorChannels.SingleAsync(x => x.Id == f.ZoneBChannelId);
            channel.ChannelCode = "greenhouse_co2_ppm";
            db.SensorChannels.Add(new SensorChannel { SensorNodeId = node.Id, SensorTypeId = channel.SensorTypeId,
                ChannelCode = "unbound_channel", CreatedAt = DateTimeOffset.UtcNow });
            gatewayCode = await db.Gateways.Where(x => x.Id == f.GatewayId).Select(x => x.Code).SingleAsync();
            var sensorGateway = new Gateway { Code = "SG-v2-" + Guid.NewGuid().ToString("N"), Name = "Dynamic SG",
                GatewayType = GatewayTypes.Sensor, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(sensorGateway); await db.SaveChangesAsync();
            var gatewaySetup = await db.Set<InstallationDeviceSetup>().SingleAsync(x => x.UavId == f.UavId);
            gatewaySetup.UavId = null; gatewaySetup.GatewayId = sensorGateway.Id; gatewaySetup.ZoneId = f.ZoneBId;
            var zoneTerm = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ElectronicRentalId == f.ElectronicRentalId && x.ZoneId == f.ZoneBId);
            db.Add(new RentalInstalledSerial { RentalZoneId = zoneTerm.Id, SetupId = gatewaySetup.Id });
            db.Add(new GatewaySensorRegistration { UavGatewayId = f.GatewayId, SensorGatewayId = sensorGateway.Id,
                SensorNodeId = node.Id, RegisteredByUserId = f.AdminId, RegisteredAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        await factory.SeedDeviceCredentialAsync(f.GatewayId);
        using var device = factory.CreateApiClient();
        device.DefaultRequestHeaders.Add("X-Gateway-Code", gatewayCode);
        device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        var targets = await Data(await device.GetAsync($"/api/device/gateways/{f.GatewayId}/collection-targets"));
        var target = Assert.Single(targets.EnumerateArray());
        var allowed = Assert.Single(target.GetProperty("channels").EnumerateArray());
        Assert.Equal("greenhouse_co2_ppm", allowed.GetProperty("channelCode").GetString());
        Assert.Equal(serialCode, allowed.GetProperty("sensorInstanceCode").GetString());
        var timestamp = DateTimeOffset.UtcNow.AddSeconds(-1);
        object Record(string key, string code, string? instance) => new { sensorNodeCode = nodeCode, channelCode = code,
            sensorInstanceCode = instance, sourceRecordKey = key, value = 401.25m, qualityStatus = "VALID", measuredAt = timestamp, collectedAt = timestamp };
        var path = $"/api/device/gateways/{f.GatewayId}/sync";
        var records = new[] { Record("v2-ok", "greenhouse_co2_ppm", serialCode), Record("v2-wrong", "greenhouse_co2_ppm", "OTHER"),
            Record("v2-unknown", "unknown", serialCode), Record("v2-unbound", "unbound_channel", serialCode),
            Record("v1-compatible", "greenhouse_co2_ppm", null) };
        var result = await Data(await device.PostAsJsonAsync(path, new { batchKey = "dynamic-partial", records }));
        Assert.Equal(2, result.GetProperty("accepted").GetInt32());
        Assert.Equal(3, result.GetProperty("rejected").GetInt32());
        object Archived(int sequence, string instance, string code) => new { sensorNodeCode = nodeCode,
            sourceRecordKey = $"{nodeCode}-{sequence}", payload = new { schemaVersion = 2, deviceCode = nodeCode,
                recordId = $"{nodeCode}-{sequence}", sequence, timeSynced = false,
                measurements = new[] { new { sensorInstanceCode = instance, channelCode = code, value = (decimal?)null, qualityStatus = "SENSOR_ERROR" } } } };
        var archive = await Data(await device.PostAsJsonAsync(path, new { batchKey = "dynamic-archive", records = Array.Empty<object>(),
            unresolvedRecords = new[] { Archived(1, serialCode, "greenhouse_co2_ppm"), Archived(2, "OTHER", "greenhouse_co2_ppm"),
                Archived(3, serialCode, "unbound_channel") } }));
        Assert.Equal(new[] { "ACCEPTED", "REJECTED", "REJECTED" }, archive.GetProperty("unresolvedRecords").EnumerateArray()
            .Select(x => x.GetProperty("status").GetString()).ToArray());
        var completeBatch = new { batchKey = "dynamic-complete", records = new[] { Record("v2-ok", "greenhouse_co2_ppm", serialCode) } };
        var duplicate = await Data(await device.PostAsJsonAsync(path, completeBatch));
        Assert.Equal(1, duplicate.GetProperty("duplicates").GetInt32());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var reading = await db.SensorReadings.SingleAsync(x => x.SensorChannelId == f.ZoneBChannelId && x.SourceRecordKey == "v2-ok");
            Assert.Equal(serialCode, reading.HistoricalSensorSerial);
            Assert.Equal(serialId, reading.HistoricalSerialId); Assert.Equal(setupId, reading.HistoricalSetupId);
            Assert.Equal("greenhouse_co2_ppm", reading.HistoricalChannelCode);
            var binding = await db.Set<InstallationChannelBinding>().SingleAsync(x => x.SensorChannelId == f.ZoneBChannelId);
            binding.ReleasedAt = DateTimeOffset.UtcNow;
            (await db.SensorNodes.SingleAsync(x => x.Id == f.ZoneBNodeId)).SerialNumber = "REPLACED-NODE";
            await db.SaveChangesAsync();
        }
        var retry = await Data(await device.PostAsJsonAsync(path, completeBatch));
        Assert.Equal(duplicate.ToString(), retry.ToString());
        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await finalDb.SensorReadings.CountAsync(x => x.SensorChannelId == f.ZoneBChannelId));
        Assert.Equal(serialCode, await finalDb.SensorReadings.Where(x => x.SensorChannelId == f.ZoneBChannelId && x.SourceRecordKey == "v2-ok")
            .Select(x => x.HistoricalSensorSerial).SingleAsync());
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
}

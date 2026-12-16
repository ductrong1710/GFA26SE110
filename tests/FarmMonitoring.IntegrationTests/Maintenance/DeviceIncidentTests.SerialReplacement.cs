using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public partial class DeviceIncidentTests
{
    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData("SENSOR_GATEWAY", null, null, true)]
    [InlineData("SENSOR_GATEWAY", null, "NODEMCU_V2_ESP12E", true)]
    [InlineData(null, null, "NODEMCU_V2_ESP12E", false)]
    [InlineData("SENSOR_GATEWAY", "NODEMCU_V2_ESP12E", "NODEMCU_V2_ESP12E", true)]
    [InlineData("SENSOR_GATEWAY", "OTHER_BOARD", "NODEMCU_V2_ESP12E", false)]
    [InlineData("SENSOR_GATEWAY", "NODEMCU_V2_ESP12E", null, false)]
    [InlineData("SENSOR_GATEWAY", null, "OTHER_BOARD", false)]
    public void Board_profile_respects_legacy_metadata_and_explicit_mismatches(
        string? role, string? stored, string? configured, bool expected)
    {
        var profile = new InstallationFieldRepository.ConfigurationProfile(null, stored, role);
        Assert.Equal(expected, profile.MatchesBoard(configured));
    }

    [Theory]
    [InlineData("follow-up")]
    [InlineData("sensor")]
    [InlineData("uav")]
    [InlineData("gateway")]
    [InlineData("relay")]
    public async Task Electronic_serial_replacement_opens_only_on_final_approval(string kind)
    {
        var followUp = kind == "follow-up";
        var sensor = kind == "sensor" || followUp;
        await using var api = new ApiFactory { SeedAccountDomain = "example.test" };
        await api.InitializeAsync();
        using var admin = await Login(api, api.SeedAdminEmail);
        using var owner = await Login(api, api.SeedOwnerEmail);
        var farm = await new RentalEntitlementTests(api).SeedMf01FarmGraphAsync();
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rights = scope.ServiceProvider.GetRequiredService<IRentalEntitlementService>();
        await db.Set<ElectronicRental>().Where(r => r.Id == farm.ElectronicRentalId)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.ActivatedAt, DateTimeOffset.UtcNow));
        var originalSensor = await db.Set<InstallationDeviceSetup>().Include(s => s.StockSerial).ThenInclude(s => s.Device)
            .SingleAsync(s => s.SensorNodeId == farm.ZoneBNodeId);
        var sensorGateway = await SeedReplacementCluster(db, originalSensor, farm);
        var relayReplacement = kind == "relay";
        Gateway? secondGround = null;
        if (relayReplacement)
        {
            var secondSensor = await db.Set<InstallationDeviceSetup>().Include(s => s.StockSerial).ThenInclude(s => s.Device)
                .SingleAsync(s => s.SensorNodeId == farm.ZoneANodeId);
            secondGround = await SeedReplacementCluster(db, secondSensor, farm);
        }
        var old = await db.Set<InstallationDeviceSetup>().Include(s => s.StockSerial).ThenInclude(s => s.Device)
            .SingleAsync(s => sensor ? s.SensorNodeId == farm.ZoneBNodeId : kind == "uav" ? s.UavId == farm.UavId : s.GatewayId == (relayReplacement ? farm.GatewayId : sensorGateway.Id));
        var replacementUav = new Uav { Code = "UAV-B", Name = "Thiết bị thay thế", Status = "READY", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(replacementUav);
        var replacementGateway = new Gateway { Code = "GW-NEW", GatewayType = relayReplacement ? "UAV_GATEWAY" : "SENSOR_GATEWAY", Name = "Bộ thu mới", IsActive = true, Status = "READY", CreatedAt = DateTimeOffset.UtcNow };
        db.Add(replacementGateway);
        if (kind == "uav" || relayReplacement) { old.EquipmentScope = "FARM"; old.FarmId = farm.FarmId; old.ZoneId = null; }
        if (sensor) await db.Set<ProposalLine>().Where(l => l.Id == old.StockSerial.ProposalLineId)
            .ExecuteUpdateAsync(update => update.SetProperty(l => l.MonthlyRentVnd, 175000m));
        var newStock = new InventoryDevice { ProductId = old.StockSerial.Device.ProductId, StockImportId = old.StockSerial.Device.StockImportId,
            DeviceCode = "MF03-SPARE-B", Status = InventoryDeviceStatus.Available, ImportDate = DateOnly.FromDateTime(DateTime.UtcNow) };
        db.Add(newStock);
        var spares = new List<InventoryDevice> { newStock };
        if (followUp)
        {
            foreach (var code in new[] { "MF03-UNUSED", "MF03-LATE" })
            {
                var spare = new InventoryDevice { ProductId = newStock.ProductId, StockImportId = newStock.StockImportId,
                    DeviceCode = code, Status = InventoryDeviceStatus.Available, ImportDate = newStock.ImportDate };
                db.Add(spare);
                spares.Add(spare);
            }
        }
        await db.SaveChangesAsync();
        if (kind == "gateway")
        {
            var zoneTerm = await db.Set<ElectronicRentalZone>().SingleAsync(z => z.ElectronicRentalId == farm.ElectronicRentalId && z.ZoneId == farm.ZoneBId);
            db.Add(new RentalInstalledSerial { RentalZoneId = zoneTerm.Id, SetupId = old.Id });
            await db.SaveChangesAsync();
        }
        var technician = await Data(await api.CreateFixtureUserAsync(admin, new { email = "serial-tech@example.test", fullName = "Kỹ thuật viên",
            password = "Test-password-123!", roles = new[] { "Technician" } }));
        using var tech = await Login(api, "serial-tech@example.test");
        async Task<JsonElement> Post(HttpClient client, string url, object body)
        {
            var response = await client.PostAsJsonAsync(url, body);
            Assert.True(response.IsSuccessStatusCode, $"POST {url} returned {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return await Data(response);
        }
        var incident = await Post(owner, "/api/device-incidents", new { rentalContractId = farm.ContractId, stockSerialId = old.StockSerialId, description = "Thiết bị gặp sự cố." });
        var visit = DateTimeOffset.UtcNow.AddDays(1);
        var job = await Post(admin, $"/api/device-incidents/{incident.GetProperty("id")}/jobs", new { type = "REPAIR", technicianId = technician.GetProperty("id"),
            departureAt = visit.AddMinutes(-30), scheduledAt = visit, scheduledEndAt = visit.AddHours(2), note = "Thay thiết bị." });
        var id = job.GetProperty("id").GetInt32();
        var path = $"/api/service-jobs/{id}";
        await Post(tech, path + "/assignment-response", new { expectedRevision = 1, accept = true });
        await Post(tech, path + "/start", new { expectedRevision = 2 });
        var rev = 3;
        if (followUp)
        {
            var progress = new { expectedRevision = rev++, completedWork = "Đã kiểm đường nguồn.", remainingWork = "Thay cảm biến.",
                stopReason = "Thiếu spare.", materialsNeeded = "Cần cảm biến cùng SKU.", needs = new[] { new { productId = newStock.ProductId, quantity = 3 } }, proposedAt = visit.AddDays(2) };
            await Post(tech, path + "/visits/1/progress", progress);
            await Post(tech, path + "/visits/1/progress", progress);
            var schedule = new { expectedRevision = rev, technicianId = technician.GetProperty("id"), type = "REPAIR",
                departureAt = visit.AddDays(2).AddMinutes(-30), scheduledAt = visit.AddDays(2), scheduledEndAt = visit.AddDays(2).AddHours(2), note = "Bổ sung cảm biến." };
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/assignment", schedule)).StatusCode);
            var progressView = await Data(await owner.GetAsync(path + "/visits"));
            Assert.Equal(progress.remainingWork, progressView[0].GetProperty("remainingWork").GetString());
            var returned = await Post(tech, path + "/visits/1/return", new { expectedRevision = rev++, items = Array.Empty<object>() });
            Assert.Equal("WAITING_FOLLOW_UP", returned.GetProperty("status").GetString());
            var assignments = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
                admin.PostAsJsonAsync(path + "/assignment", schedule with { expectedRevision = rev })));
            Assert.Single(assignments, result => result.IsSuccessStatusCode);
            Assert.Single(assignments, result => result.StatusCode == HttpStatusCode.Conflict);
            rev++;
            await Post(tech, path + "/assignment-response", new { expectedRevision = rev++, accept = true });
            await Post(tech, path + "/start", new { expectedRevision = rev++ });
        }
        var materials = path + "/material-requests";
        var productId = newStock.ProductId;
        var request = await Post(tech, materials, new { requestId = Guid.NewGuid().ToString("N"), reason = "Thay cùng SKU.", lines = new[] { new { productId, quantity = spares.Count } } });
        var item = materials + "/" + request.GetProperty("id");
        await Post(admin, item + "/quantity-review", new { expectedVersion = 1, approve = true });
        await Post(tech, item + "/serials", new { expectedVersion = 1, serials = spares.Select(s => new { productId, serial = s.DeviceCode }) });
        Assert.Empty((await Data(await tech.GetAsync(path + "/replacement-options"))).EnumerateArray());
        await Post(admin, item + "/issue-review", new { expectedVersion = 1, approve = true });
        var option = Assert.Single((await Data(await tech.GetAsync(path + "/replacement-options"))).EnumerateArray(),
            x => x.GetProperty("code").GetString() == newStock.DeviceCode);
        var plans = await Post(tech, $"/api/operations/service-jobs/{id}/plans", new { expectedRevision = rev++, materialSerialId = option.GetProperty("materialSerialId"),
            note = "Thay serial cùng SKU.", lines = Array.Empty<object>() });
        var planId = plans[0].GetProperty("id").GetInt32();
        var plan = $"/api/operations/service-plans/{planId}";
        await Post(admin, plan + "/review", new { expectedRevision = rev++, approve = true, note = "Đã đối chiếu phiếu xuất." });
        await Post(tech, plan + "/execute", new { expectedRevision = rev++, replacementStep = "remove", fieldNote = "KTV giữ thiết bị hỏng tại vườn." });
        Assert.NotNull(await db.Set<InstallationDeviceSetup>().Where(s => s.Id == old.Id).Select(s => s.ReleasedAt).SingleAsync());
        var removed = await Data(await tech.GetAsync(path));
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("currentDeviceCode").ValueKind);
        Assert.Equal(sensor ? "SENSOR" : kind == "uav" ? "UAV" : "GATEWAY", removed.GetProperty("installedDevice").GetProperty("kind").GetString());
        if (kind == "uav")
        {
            var reserved = new Mission { FarmId = farm.FarmId, UavId = replacementUav.Id, GatewayId = farm.GatewayId,
                Name = "Scheduled inspection", Status = MissionStatus.SCHEDULED, CreatedAt = DateTimeOffset.UtcNow, CreatedByUserId = farm.OwnerId };
            db.Add(reserved);
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(plan + "/execute",
                new { expectedRevision = rev, replacementStep = "install", hardwareCode = replacementUav.Code })).StatusCode);
            Assert.False(await db.Set<InstallationDeviceSetup>().AnyAsync(s => s.ServicePlanId == planId));
            reserved.Status = MissionStatus.COMPLETED;
            await db.SaveChangesAsync();
        }
        await Post(tech, plan + "/execute", new { expectedRevision = rev++, replacementStep = "install", hardwareCode = kind == "gateway" || relayReplacement ? replacementGateway.Code : replacementUav.Code });
        var setup = await db.Set<InstallationDeviceSetup>().AsNoTracking().Include(s => s.StockSerial).SingleAsync(s => s.ServicePlanId == planId);
        Assert.Null(setup.TripId);
        Assert.Null(setup.StockSerial.ReportId);
        var resource = sensor ? RentalEntitlementResource.SensorChannel : kind == "uav" ? RentalEntitlementResource.Uav : relayReplacement ? RentalEntitlementResource.UavGateway : RentalEntitlementResource.SensorGateway;
        Task<RentalEntitlementDecision> Check(DateTimeOffset at) => rights.AuthorizeAsync(new(farm.FarmId, farm.OwnerId, resource,
            sensor ? farm.ZoneBChannelId : kind == "uav" ? replacementUav.Id : replacementGateway.Id, kind == "uav" || relayReplacement ? null : farm.ZoneBId, at));
        Assert.False((await Check(DateTimeOffset.UtcNow)).Allowed);
        {
            var verify = new { expectedRevision = rev, replacementStep = "verify", fieldNote = "Chưa có số đo." };
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(plan + "/execute", verify)).StatusCode);
            var gw = await db.Gateways.SingleAsync(g => g.Id == farm.GatewayId);
            using var mobile = await ReplacementDeviceClient(api, db, relayReplacement ? replacementGateway : gw);
            using var ground = await ReplacementDeviceClient(api, db, kind == "gateway" ? replacementGateway : sensorGateway);
            const string configs = "/api/device/installation-configurations";
            var configurations = (await Data(await mobile.GetAsync(configs))).EnumerateArray().ToArray();
            Assert.Equal(secondGround == null ? 1 : 2, configurations.Length);
            var config = configurations.Single(c => c.GetProperty("configuration").GetProperty("zoneId").GetInt32() == farm.ZoneBId);
            var configId = config.GetProperty("id").GetInt32();
            var ack = new { version = config.GetProperty("version"), hash = config.GetProperty("hash") };
            await Post(mobile, $"{configs}/{configId}/acknowledge", ack);
            await Post(ground, $"{configs}/{configId}/acknowledge", ack);
            if (secondGround != null)
            {
                Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(plan + "/execute", verify)).StatusCode);
                var second = configurations.Single(c => c.GetProperty("configuration").GetProperty("zoneId").GetInt32() == farm.ZoneAId);
                var secondPath = $"{configs}/{second.GetProperty("id")}/acknowledge";
                var secondAck = new { version = second.GetProperty("version"), hash = second.GetProperty("hash") };
                using var groundA = await ReplacementDeviceClient(api, db, secondGround);
                await Post(mobile, secondPath, secondAck);
                await Post(groundA, secondPath, secondAck);
            }
            if (sensor)
            {
                await Post(tech, plan + "/execute", new { expectedRevision = rev++, replacementStep = "test" });
                var attempt = Assert.Single((await Data(await mobile.GetAsync("/api/device/installation-tests"))).EnumerateArray());
                var executionId = attempt.GetProperty("executionId");
                var events = $"/api/device/installation-tests/{attempt.GetProperty("id")}/events";
                await Post(mobile, events, new { action = "flight-start", executionId });
                var measuredAt = DateTimeOffset.UtcNow;
                var requestId = Guid.NewGuid();
                await Post(mobile, events, new { action = "flight-end", executionId, requestId });
                await Post(mobile, events, new { action = "sync-start", executionId, requestId });
                await Post(mobile, events, new { action = "records", executionId, requestId, records = new[] { new { key = "r1", configurationId = configId,
                    configurationHash = ack.hash, serialId = setup.StockSerialId, channelCode = "B", sampleKey = "s1", value = 21, measuredAt } } });
                await Post(mobile, events, new { action = "sync-complete", executionId, requestId, receiptKeys = new[] { "r1" } });
            }
        }
        await Post(tech, plan + "/execute", new { expectedRevision = rev++, replacementStep = "verify", fieldNote = "MF02 và KTV đã kiểm đúng serial." });
        var report = await Post(tech, path + "/reports", new { expectedRevision = rev++, cause = "Thiết bị hỏng.", work = "Thay serial.", components = newStock.DeviceCode,
            testResults = "Đạt.", notes = "Đã ghi nhận.", connectivityPassed = true, operationPassed = true });
        Assert.Contains(newStock.DeviceCode, report.GetProperty("serialReplacementJson").GetString());
        if (followUp)
        {
            var views = await Data(await tech.GetAsync(path + "/visits"));
            Assert.Equal(2, views.GetArrayLength());
            Assert.Equal(4, views[0].GetProperty("items").GetArrayLength());
            var entries = new[] {
                new { deviceId = newStock.Id, disposition = "installed", note = "" },
                new { deviceId = old.StockSerial.InventoryDeviceId, disposition = "damaged", note = "Đã tháo, lỗi nguồn." },
                new { deviceId = spares[1].Id, disposition = "unused", note = "" },
                new { deviceId = spares[2].Id, disposition = "missing", note = "Đang chuyển về sau." } };
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await tech.PostAsJsonAsync(path + "/visits/2/return",
                new { expectedRevision = rev, items = entries.Skip(1) })).StatusCode);
            await Post(tech, path + "/visits/2/return", new { expectedRevision = rev++, items = entries });
            var receive = path + $"/visits/2/items/{spares[1].Id}/receive";
            var receipt = new { expectedRevision = rev++, condition = "good", evidence = "Phiếu nhận 01, spare kiểm tốt." };
            Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync(receive, receipt)).StatusCode);
            await Post(admin, receive, receipt);
            await Post(admin, receive, receipt);
            await Post(admin, path + $"/visits/2/items/{old.StockSerial.InventoryDeviceId}/receive",
                new { expectedRevision = rev++, condition = "damaged", evidence = "Phiếu nhận 02, lỗi nguồn." });
        }
        var reportId = report.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/approve", new { expectedRevision = rev, reportId, note = "Duyệt." })).StatusCode);
        await Post(owner, path + "/confirm-operation", new { expectedRevision = rev++, reportId, note = "Đã kiểm tra đúng bản." });
        var beforeApproval = DateTimeOffset.UtcNow;
        Assert.False((await Check(beforeApproval)).Allowed);
        var approval = new { expectedRevision = rev, reportId, note = "Duyệt." };
        await Post(admin, path + "/approve", approval);
        await Post(admin, path + "/approve", approval);
        Assert.False((await Check(beforeApproval)).Allowed);
        var decision = await Check(DateTimeOffset.UtcNow);
        Assert.True(decision.Allowed, decision.ReasonCode);
        Assert.Equal(setup.Id, decision.SetupId);
        Assert.Equal(setup.StockSerialId, decision.SerialId);
        Assert.True(decision.EffectiveFrom > beforeApproval);
        if (sensor)
        {
            var terms = await db.Set<ElectronicRentalZone>().SingleAsync(z => z.ElectronicRentalId == farm.ElectronicRentalId && z.ZoneId == farm.ZoneBId);
            var devices = await FarmMonitoring.Infrastructure.Persistence.Repositories.CropConversionRepository.RentalDevicesAsync(db, terms, default);
            var device = Assert.Single(devices);
            Assert.Equal(setup.Id, device.SetupId);
            Assert.Equal(newStock.DeviceCode, device.Serial);
            Assert.Equal(175000m, device.MonthlyRentVnd);
            Assert.Equal(terms.StartsAt, device.StartsAt);
            Assert.Equal(terms.EndsAt, device.EndsAt);
        }
        if (followUp)
        {
            var late = path + $"/visits/2/items/{spares[2].Id}/receive";
            await Post(admin, late, new { expectedRevision = rev + 1, condition = "good", evidence = "Phiếu nhận bổ sung, đã kiểm tốt." });
            var view = (await Data(await admin.GetAsync(path + "/visits")))[0];
            Assert.Equal(3, view.GetProperty("items").EnumerateArray().Count(i => i.GetProperty("receiptMovementId").ValueKind == JsonValueKind.Number));
            Assert.Empty((await Data(await owner.GetAsync(path + "/visits")))[0].GetProperty("items").EnumerateArray());
            var returnedIds = spares.Skip(1).Select(s => s.Id).ToArray();
            Assert.Equal(2, await db.Set<StockMovement>().CountAsync(m => returnedIds.Contains(m.Device.Id) && m.Status == InventoryDeviceStatus.Available));
            Assert.Equal(InventoryDeviceStatus.Damaged, await db.Set<InventoryDevice>().Where(d => d.Id == old.StockSerial.InventoryDeviceId).Select(d => d.Status).SingleAsync());
        }
        var nextIncident = await Post(owner, "/api/device-incidents", new { rentalContractId = farm.ContractId,
            stockSerialId = setup.StockSerialId, description = "Kiểm tra serial đang vận hành." });
        Assert.Equal(newStock.DeviceCode, nextIncident.GetProperty("installedDevice").GetProperty("serial").GetString());
    }

    private static async Task<HttpClient> ReplacementDeviceClient(ApiFactory api, AppDbContext db, Gateway gateway)
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.GatewayCredentials.Add(new GatewayCredential { GatewayId = gateway.Id, KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))),
            KeyPrefix = key[..8], CreatedAt = DateTimeOffset.UtcNow, IsActive = true });
        await db.SaveChangesAsync();
        var client = api.CreateApiClient();
        client.DefaultRequestHeaders.Add("X-Gateway-Code", gateway.Code);
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    private static async Task<Gateway> SeedReplacementCluster(AppDbContext db, InstallationDeviceSetup old, RentalEntitlementTests.Mf01Fixture farm)
    {
        var mobile = await db.Gateways.SingleAsync(g => g.Id == farm.GatewayId);
        mobile.UavId = farm.UavId;
        var groundCode = $"GW-{old.ZoneId}";
        var ground = new Gateway { GatewayType = "SENSOR_GATEWAY", Code = groundCode, Name = "Bộ thu", IsActive = true, Status = "READY", CreatedAt = DateTimeOffset.UtcNow };
        db.Gateways.Add(ground);
        var inventory = new InventoryDevice { DeviceCode = groundCode, ProductId = old.StockSerial.Device.ProductId, StockImportId = old.StockSerial.Device.StockImportId,
            ImportDate = DateOnly.FromDateTime(DateTime.UtcNow), Status = InventoryDeviceStatus.Issued };
        db.Add(inventory);
        await db.SaveChangesAsync();
        var station = new InstallationDeviceSetup { TripId = old.TripId, ZoneId = old.ZoneId, GatewayId = ground.Id, Latitude = 0, Longitude = 0,
            StockSerial = new InstallationStockSerial { InventoryDeviceId = inventory.Id, ReportId = old.StockSerial.ReportId },
            FunctionalCheck = true, ConfiguredAt = DateTimeOffset.UtcNow };
        db.Add(station);
        await db.SaveChangesAsync();
        var relay = await db.Set<InstallationDeviceSetup>().SingleAsync(s => s.GatewayId == mobile.Id);
        var registration = new GatewaySensorRegistration { UavGatewayId = mobile.Id, SensorGatewayId = ground.Id, SensorNodeId = old.SensorNodeId!.Value,
            RegisteredAt = DateTimeOffset.UtcNow, RegisteredByUserId = farm.AdminId };
        var payload = new FieldClusterConfiguration(farm.FarmId, old.ZoneId!.Value, farm.UavId, relay.StockSerialId, mobile.Code, station.StockSerialId,
            ground.Code, null, old.ZoneId == farm.ZoneBId ? "B" : "A", 0, 0, true, [new(old.Id, old.StockSerialId, old.StockSerial.Device.DeviceCode, null, null, 0, 0,
                [new("temperature", old.ZoneId == farm.ZoneBId ? "B" : "A")])]);
        db.Add(new InstallationGatewayConfiguration { Registration = registration, JobId = farm.JobId, SensorGatewaySetupId = station.Id, UavGatewaySetupId = relay.Id,
            Version = 1, SavedAt = DateTimeOffset.UtcNow, SavedByUserId = farm.AdminId, PayloadJson = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            PayloadHash = new string('a', 64) });
        await db.SaveChangesAsync();
        return ground;
    }
}

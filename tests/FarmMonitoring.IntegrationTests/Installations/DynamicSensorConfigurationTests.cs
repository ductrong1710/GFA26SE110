using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[CollectionDefinition("PostgreSQL Dynamic Sensors", DisableParallelization = true)]
public sealed class DynamicSensorCollection : ICollectionFixture<ApiFactory>;

[Collection("PostgreSQL Dynamic Sensors")]
public sealed class DynamicSensorConfigurationTests(ApiFactory factory)
{
    [Fact]
    public async Task Installation_bootstrap_is_scoped_before_acceptance_without_enabling_collection()
    {
        var f = await Seed();
        using var admin = await Login("admin@example.com");
        using var tech = await Login("phase9-tech@example.com");
        int piId, nodeId, farmId, zoneId; string piCode, nodeCode;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var reg = await db.GatewaySensorRegistrations.Include(x => x.SensorNode).ThenInclude(x => x.Zone)
                .Include(x => x.UavGateway).SingleAsync(x => x.SensorGatewayId == f.Gateway);
            piId = reg.UavGatewayId; piCode = reg.UavGateway.Code; nodeId = reg.SensorNodeId;
            nodeCode = reg.SensorNode.DeviceCode; farmId = reg.SensorNode.Zone.FarmId; zoneId = reg.SensorNode.ZoneId;
            var setup = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
                .SingleAsync(x => x.StockSerialId == f.GatewaySerial);
            setup.ZoneId = zoneId; setup.FarmId = null; setup.Latitude = 0; setup.Longitude = 0;
            var product = new InventoryDeviceType { Title = "Bootstrap board", DeploymentRole = "SENSOR_GATEWAY",
                SensorBoardCode = FarmMonitoring.Application.Features.Equipment.InstallationHardwareCatalog.NodeMcu };
            db.Add(product); await db.SaveChangesAsync(); setup.StockSerial.Device.ProductId = product.Id;
            var job = await db.InstallationJobs.SingleAsync(x => x.Id == f.Job);
            job.Status = InstallationJobStatus.IN_PROGRESS;
            // The entitlement seed predates the approved survey required by the setup wizard.
            var request = await db.InstallationRequests.Include(x => x.Proposal).ThenInclude(x => x.Lines)
                .SingleAsync(x => x.Id == job.InstallationRequestId);
            var proposal = request.Proposal;
            var zones = await db.Set<ElectronicRentalZone>().Where(x => x.ElectronicRentalId ==
                db.Set<ElectronicRental>().Single(r => r.ProposalId == proposal.Id).Id)
                .ToDictionaryAsync(x => x.SurveyZoneId, x => x.ZoneId);
            request.SurveyZoneLinksJson = JsonSerializer.Serialize(zones);
            var approved = proposal.Lines.Select(line => new ApprovedRentalZone(Guid.NewGuid(), line.SurveyZoneId!.Value,
                line.InstallationLocation, 2, 500, 1000, null,
                [new ApprovedRentalDevice(new(line.PublicContentId, line.Quantity, line.InstallationLocation,
                    line.DeviceType, InventoryDeviceTypeId: product.Id), 1000)])).ToArray();
            var source = new OnlineConsultationReport
            {
                ConsultationId = proposal.ConsultationId, EngineerId = proposal.CreatedByUserId,
                Version = 1, Revision = 1, CreatedAt = DateTimeOffset.UtcNow, Status = OnlineReportStatus.Approved,
                ContentJson = JsonSerializer.Serialize(new { farmName = "Setup farm", address = "Test farm",
                    latitude = 0, longitude = 0, areaUnit = "ha",
                    zones = approved.Select(z => new { key = z.SourceZoneKey, name = z.Name, crop = "Rice", power = "GRID" }) })
            };
            db.Add(source);
            await db.SaveChangesAsync();
            using var incomplete = await tech.GetAsync($"/api/installation-jobs/{f.Job}/device-setup/{f.GatewaySerial}");
            Assert.Equal(HttpStatusCode.Conflict, incomplete.StatusCode);
            Assert.DoesNotContain("deviceSecret", await incomplete.Content.ReadAsStringAsync());
            proposal.SourceReportId = source.Id;
            proposal.SourceReportRevision = source.Revision;
            proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(approved, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var trip = await db.Set<InstallationTrip>().SingleAsync(x => x.JobId == f.Job);
            trip.InstallationCompletedAt = null;
            var piSetup = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
                .SingleAsync(x => x.GatewayId == piId && x.ReleasedAt == null);
            var cluster = new FieldClusterConfiguration(farmId, zoneId, reg.UavGateway.UavId!.Value,
                piSetup.StockSerialId, piSetup.StockSerial.Device.DeviceCode, f.GatewaySerial, setup.StockSerial.Device.DeviceCode,
                null, nodeCode, 0, 0, false, [], product.SensorBoardCode);
            var payload = JsonSerializer.Serialize(cluster, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            db.Add(new InstallationGatewayConfiguration { JobId = f.Job, RegistrationId = reg.Id, SensorGatewaySetupId = setup.Id,
                UavGatewaySetupId = piSetup.Id, Version = 1, PayloadJson = payload, PayloadHash = DynamicSensorRules.Hash(payload),
                SavedByUserId = f.Actor, SavedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var setupPath = $"/api/installation-jobs/{f.Job}/device-setup/{f.GatewaySerial}";
        var setupView = await Data(await tech.GetAsync(setupPath));
        Assert.Equal(f.Job, setupView.GetProperty("jobId").GetInt32());
        Assert.Equal(f.GatewaySerial, setupView.GetProperty("serialId").GetInt32());
        Assert.False(setupView.GetProperty("bootstrapReady").GetBoolean());
        Assert.DoesNotContain("deviceSecret", setupView.GetRawText());
        Assert.DoesNotContain("provisioningSecret", setupView.GetRawText());
        Assert.DoesNotContain("gatewayPassword", setupView.GetRawText());
        var store = new BootstrapMemoryStore();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<FarmMonitoring.Application.Features.Sensors.IDeviceBootstrapStore>(store)));
        using var reader = host.CreateClient(); reader.DefaultRequestHeaders.Authorization = tech.DefaultRequestHeaders.Authorization;
        var path = $"/api/installation-jobs/{f.Job}/field-work/sensor-gateways/{f.GatewaySerial}/bootstrap";
        Assert.Equal(HttpStatusCode.Conflict, (await reader.GetAsync(path)).StatusCode);
        var key = (await Data(await admin.PostAsync($"/api/gateways/{piId}/credential", null))).GetProperty("apiKey").GetString();
        using var device = host.CreateClient(); device.DefaultRequestHeaders.Add("X-Gateway-Code", piCode); device.DefaultRequestHeaders.Add("X-Api-Key", key);
        var root = $"/api/device/gateways/{piId}/installation-jobs/{f.Job}";
        var target = Assert.Single((await Data(await device.GetAsync(root + "/bootstrap-targets"))).EnumerateArray());
        Assert.Equal(f.GatewaySerial, target.GetProperty("serialId").GetInt32());
        Assert.Equal(nodeId, target.GetProperty("sensorNodeId").GetInt32());
        var input = new FarmMonitoring.Application.Features.Sensors.DeviceBootstrap { SchemaVersion = 1, DeviceCode = nodeCode,
            NodeId = nodeId, FarmId = farmId, ZoneId = zoneId, GatewaySsid = "Fixture AP", GatewayPassword = "fixture-wifi-pass",
            GatewayBaseUrl = "http://192.168.7.1", DeviceSecret = "fixture-device-secret", ProvisioningSecret = "fixture-independent-signing-key-32-chars" };
        var publish = root + $"/sensor-bootstrap/{f.Gateway}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.PutAsJsonAsync(publish, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync($"/api/device/gateways/{f.Gateway}/installation-jobs/{f.Job}/bootstrap-targets")).StatusCode);
        // Legacy/manual cluster saves never implicitly authorize managed enrollment.
        Assert.Empty((await Data(await device.GetAsync($"/api/device/gateways/{piId}/installation-setup-targets"))).EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsJsonAsync(root + $"/sensor-bootstrap/{f.GatewaySerial}/reconcile", new { })).StatusCode);
        await Data(await device.PutAsJsonAsync(publish, input));
        var response = await reader.GetAsync(path);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var data = await Data(response); Assert.Equal(nodeId, data.GetProperty("nodeId").GetInt32());
        Assert.Equal(input.DeviceSecret, data.GetProperty("deviceSecret").GetString());
        Assert.Equal(1, store.Writes);
        Assert.Equal(HttpStatusCode.Conflict, (await reader.GetAsync($"/api/installation-jobs/{f.Job}/field-work/sensor-gateways/{f.SensorSerial}/bootstrap")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync($"/api/sensor-nodes/{nodeId}/bootstrap")).StatusCode);
        store.Value!.PublishedAt = DateTimeOffset.UtcNow.AddHours(-25);
        Assert.Equal(HttpStatusCode.Conflict, (await reader.GetAsync(path)).StatusCode);
        store.Value.PublishedAt = DateTimeOffset.UtcNow;
        input.ZoneId++;
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PutAsJsonAsync(publish, input)).StatusCode);
        input.ZoneId--;
        foreach (var roleName in new[] { FarmMonitoring.Domain.Constants.RoleNames.FarmOwner, FarmMonitoring.Domain.Constants.RoleNames.FarmEngineer, FarmMonitoring.Domain.Constants.RoleNames.Technician })
        {
            string email;
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var role = await db.Roles.SingleAsync(x => x.Name == roleName);
                var hash = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.PasswordHash).SingleAsync();
                email = "bootstrap-" + Guid.NewGuid().ToString("N") + "@example.test";
                db.Add(new User { Email = email, FullName = "Unauthorized bootstrap reader", PasswordHash = hash,
                    UserRoles = [new UserRole { RoleId = role.Id }], CreatedAt = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
            }
            using var forbidden = await Login(email);
            Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.GetAsync(setupPath)).StatusCode);
        }
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var job = await db.InstallationJobs.SingleAsync(x => x.Id == f.Job);
            Assert.Equal(InstallationJobStatus.IN_PROGRESS, job.Status);
            var trip = await db.Set<InstallationTrip>().SingleAsync(x => x.JobId == f.Job);
            Assert.Null(trip.InstallationCompletedAt);
            trip.InstallationCompletedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await reader.GetAsync(path)).StatusCode);
        Assert.Empty((await Data(await device.GetAsync(root + "/bootstrap-targets"))).EnumerateArray());
        Assert.Equal(1, store.Writes);
    }

    private sealed class BootstrapMemoryStore : FarmMonitoring.Application.Features.Sensors.IDeviceBootstrapStore
    {
        public FarmMonitoring.Application.Features.Sensors.StoredDeviceBootstrap? Value;
        public int Writes;
        public Task SaveAsync(FarmMonitoring.Application.Features.Sensors.StoredDeviceBootstrap value, CancellationToken ct)
        { Value = value; Writes++; return Task.CompletedTask; }
        public Task<FarmMonitoring.Application.Features.Sensors.StoredDeviceBootstrap?> ReadAsync(int nodeId, CancellationToken ct) => Task.FromResult(Value);
    }

    private const string Definition = """
    {"driverCode":"DHT11","driverVersion":"1.0.0","displayName":"DHT11","interfaceType":"DIGITAL",
    "supportedBoardTypes":["ESP8266"],"measurements":[{"measurementCode":"TEMPERATURE","defaultChannelCode":"temperature","unit":"C"}],
    "requiredPins":["data"],"pinConstraints":{"data":[4,5]},"configurationSchema":{"type":"object","additionalProperties":false,
    "properties":{"pin":{"type":"integer","enum":[4,5]},"enabled":{"type":"boolean"}},"required":["pin","enabled"]}}
    """;

    private async Task<(int Job, int GatewaySerial, int SensorSerial, int Actor, int Driver, int Gateway)> Seed()
    {
        var f = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var technician = await db.Users.SingleOrDefaultAsync(x => x.Email == "phase9-tech@example.com");
        if (technician is null)
        {
            var admin = await db.Users.SingleAsync(x => x.Email == "admin@example.com");
            var role = await db.Roles.SingleAsync(x => x.Name == "Technician");
            technician = new User { Email = "phase9-tech@example.com", FullName = "Phase9 technician", PasswordHash = admin.PasswordHash, CreatedAt = now };
            technician.UserRoles.Add(new UserRole { RoleId = role.Id });
            db.Add(technician); await db.SaveChangesAsync();
        }
        var job = await db.InstallationJobs.SingleAsync(x => x.Id == f.JobId);
        job.TechnicianId = technician.Id; job.TripPlanJson = "{}";
        var request = await db.InstallationRequests.SingleAsync(x => x.Id == job.InstallationRequestId); request.SurveyZoneLinksJson = "{}";
        var trip = await db.Set<InstallationTrip>().SingleAsync(x => x.JobId == job.Id); trip.InstallationStartedAt = now;
        var setup = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device).SingleAsync(x => x.Id == f.ZoneASetupId);
        var firmwareVersion = "1.9." + f.JobId;
        var manifest = DriverManifestRules.Parse(JsonSerializer.Deserialize<JsonElement>("{\"schemaVersion\":1,\"boardType\":\"ESP8266\",\"firmwareVersion\":\"" + firmwareVersion + "\",\"drivers\":[" + Definition + "]}"));
        var release = await db.Set<DriverManifestRelease>().Include(x => x.Drivers).FirstOrDefaultAsync(x => x.BoardType == "ESP8266" && x.FirmwareVersion == firmwareVersion);
        if (release is null)
        {
            release = new() { BoardType = "ESP8266", FirmwareVersion = firmwareVersion, ManifestHash = manifest.Hash, ManifestJson = manifest.Json,
                Source = "fixture", PublishedByUserId = f.AdminId, PublishedAt = now,
                Drivers = [new() { DriverCode = "DHT11", DriverVersion = "1.0.0", DisplayName = "DHT11", InterfaceType = "DIGITAL", DefinitionJson = Definition }] };
            db.Add(release); await db.SaveChangesAsync();
        }
        var driver = release.Drivers.Single(x => x.DriverCode == "DHT11"); driver.Status = "ACTIVE";
        var product = new InventoryDeviceType { Title = "Dynamic test sensor", DeploymentRole = "SENSOR", FirmwareDriverId = driver.Id };
        db.Add(product); await db.SaveChangesAsync(); setup.StockSerial.Device.ProductId = product.Id;
        var gateway = new Gateway { Code = "SG-" + Guid.NewGuid().ToString("N"), Name = "Sensor gateway", GatewayType = "SENSOR_GATEWAY", Status = "READY", CreatedAt = now };
        db.Add(gateway); await db.SaveChangesAsync();
        var gatewaySetup = await db.Set<InstallationDeviceSetup>().SingleAsync(x => x.TripId == trip.Id && x.UavId == f.UavId);
        gatewaySetup.UavId = null; gatewaySetup.GatewayId = gateway.Id;
        var uavGateway = await db.Gateways.SingleAsync(x => x.Id == f.GatewayId);
        uavGateway.UavId = f.UavId;
        db.Add(new GatewaySensorRegistration { UavGatewayId = f.GatewayId, SensorGatewayId = gateway.Id, SensorNodeId = f.ZoneANodeId,
            RegisteredByUserId = technician.Id, RegisteredAt = now });
        db.Add(new GatewayDriverReport { GatewayId = f.GatewayId, SourceGatewayId = gateway.Id, BoardType = "ESP8266", FirmwareVersion = firmwareVersion,
            ManifestHash = release.ManifestHash, ManifestJson = release.ManifestJson, LastReportedAt = now });
        await db.SaveChangesAsync();
        return (job.Id, gatewaySetup.StockSerialId, setup.StockSerialId, technician.Id, driver.Id, gateway.Id);
    }
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var login = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }
    private static string Path(int job, int serial) => $"/api/installation-jobs/{job}/field-work/sensor-configurations/{serial}";
    private static SaveDynamicSensors Input(int serial, int revision, int version = 0, int interval = 60000) => new(revision, version,
        [new(serial, new() { ["data"] = "GPIO4" }, new() { ["TEMPERATURE"] = "phase9_temperature" }, interval,
            JsonSerializer.Deserialize<JsonElement>("{\"pin\":4,\"enabled\":true}"))]);
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    [Fact]
    public async Task Measurement_schema_is_explicit_versioned_and_preserved_in_desired_payload()
    {
        var f = await Seed(); using var tech = await Login("phase9-tech@example.com");
        var path = Path(f.Job, f.GatewaySerial);
        var view = await Data(await tech.GetAsync(path));
        var input = Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32());
        var legacy = await Data(await tech.PutAsJsonAsync(path, input));
        Assert.False(legacy.GetProperty("configuration").TryGetProperty("measurementSchemaVersion", out _));
        view = await Data(await tech.GetAsync(path));
        input = input with { ExpectedRevision = view.GetProperty("jobRevision").GetInt32(), ExpectedConfigurationVersion = 1, MeasurementSchemaVersion = 2 };
        var v2 = await Data(await tech.PutAsJsonAsync(path, input));
        Assert.Equal(2, v2.GetProperty("configuration").GetProperty("measurementSchemaVersion").GetInt32());
        Assert.NotEqual(legacy.GetProperty("payloadHash").GetString(), v2.GetProperty("payloadHash").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PutAsJsonAsync(path, input with { MeasurementSchemaVersion = 3 })).StatusCode);
    }
    [Fact]
    public async Task Generated_wiring_reuses_the_published_driver_and_only_versions_pin_changes()
    {
        var f = await Seed();
        using var tech = await Login("phase9-tech@example.com");
        var path = Path(f.Job, f.GatewaySerial);
        var catalog = await Data(await tech.GetAsync(path));
        var definition = catalog.GetProperty("sensors").EnumerateArray()
            .Single(s => s.GetProperty("serialId").GetInt32() == f.SensorSerial).GetProperty("definition");
        async Task<JsonElement> Save(string pin, int version)
        {
            var view = await Data(await tech.GetAsync(path));
            var sensor = AutomaticWiring.Sensor(new(f.GatewaySerial, f.SensorSerial, pin), definition);
            return await Data(await tech.PutAsJsonAsync(path, new SaveDynamicSensors(
                view.GetProperty("jobRevision").GetInt32(), version, [sensor], 2)));
        }
        var first = await Save("GPIO4", 0);
        var same = await Save("GPIO4", 1);
        Assert.Equal(first.GetProperty("id").GetInt32(), same.GetProperty("id").GetInt32());
        var changed = await Save("GPIO5", 1);
        Assert.Equal(2, changed.GetProperty("version").GetInt32());
        Assert.NotEqual(first.GetProperty("payloadHash").GetString(), changed.GetProperty("payloadHash").GetString());
    }

    [Fact]
    public async Task Provisioning_requires_device_identity_current_revision_and_idempotent_verified_ack()
    {
        var f = await Seed(); using var tech = await Login("phase9-tech@example.com");
        using var admin = await Login("admin@example.com"); using var anonymous = factory.CreateApiClient();
        var humanPath = Path(f.Job, f.GatewaySerial);
        var view = await Data(await tech.GetAsync(humanPath));
        var saved = await Data(await tech.PutAsJsonAsync(humanPath, Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32())));
        int uavGatewayId; string gatewayCode; int nodeId;
        await using (var s = factory.Services.CreateAsyncScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            var reg = await db.GatewaySensorRegistrations.Include(x => x.UavGateway).SingleAsync(x => x.SensorGatewayId == f.Gateway);
            await db.InstallationJobs.Where(x => x.Id == f.Job).ExecuteUpdateAsync(x => x.SetProperty(j => j.Status, InstallationJobStatus.IN_PROGRESS));
            uavGatewayId = reg.UavGatewayId; gatewayCode = reg.UavGateway.Code; nodeId = reg.SensorNodeId;
        }
        var key = (await Data(await admin.PostAsync($"/api/gateways/{uavGatewayId}/credential", null))).GetProperty("apiKey").GetString();
        using var device = factory.CreateApiClient(); device.DefaultRequestHeaders.Add("X-Gateway-Code", gatewayCode);
        device.DefaultRequestHeaders.Add("X-Api-Key", key);
        var route = $"/api/device/gateways/{uavGatewayId}/sensor-configurations";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync($"/api/device/gateways/{f.Gateway}/sensor-configurations")).StatusCode);
        var offer = Assert.Single((await Data(await device.GetAsync(route))).EnumerateArray());
        Assert.Equal(saved.GetProperty("id").GetInt32(), offer.GetProperty("configurationId").GetInt32());
        var hash = offer.GetProperty("payloadHash").GetString()!;
        Assert.Equal(hash, DynamicSensorRules.Hash(offer.GetProperty("payloadJson").GetString()!));
        var ackPath = route + $"/{saved.GetProperty("id").GetInt32()}/ack";
        var ack = new SensorProvisioningAck(1, hash, f.Gateway, nodeId, "APPLIED", null);
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync(ackPath, ack with { PayloadHash = new string('0', 64) })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync(ackPath, ack with { SensorNodeId = nodeId + 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await device.PostAsJsonAsync(ackPath, ack with { Status = "ERROR", ErrorCode = "untrusted secret text" })).StatusCode);
        Assert.Equal("ERROR", (await Data(await device.PostAsJsonAsync(ackPath, ack with { Status = "ERROR", ErrorCode = "APPLY_FAILED" }))).GetProperty("status").GetString());
        await Data(await device.PostAsJsonAsync(ackPath, ack with { Status = "ERROR", ErrorCode = "STORAGE_FAILURE" }));
        Assert.Equal("APPLY_FAILED", (await Data(await device.PostAsJsonAsync(ackPath, ack with { Status = "ERROR", ErrorCode = "APPLY_FAILED" }))).GetProperty("errorCode").GetString());
        Assert.Equal("STORAGE_FAILURE", Assert.Single((await Data(await device.GetAsync(route))).EnumerateArray()).GetProperty("errorCode").GetString());
        var replies = await Task.WhenAll(device.PostAsJsonAsync(ackPath, ack), device.PostAsJsonAsync(ackPath, ack));
        foreach (var reply in replies) Assert.Equal("APPLIED", (await Data(reply)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync(ackPath, ack with { Status = "ERROR", ErrorCode = "APPLY_FAILED" })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(3, await context.Set<SensorProvisioningReceipt>().CountAsync(x => x.ConfigurationId == saved.GetProperty("id").GetInt32()));
        view = await Data(await tech.GetAsync(humanPath));
        await Data(await tech.PutAsJsonAsync(humanPath, Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32(), 1, 70000)));
        Assert.Equal(HttpStatusCode.NotFound, (await device.PostAsJsonAsync(ackPath, ack)).StatusCode);
        await context.GatewaySensorRegistrations.Where(x => x.SensorGatewayId == f.Gateway).ExecuteUpdateAsync(x => x.SetProperty(r => r.RevokedAt, DateTimeOffset.UtcNow));
        Assert.Empty((await Data(await device.GetAsync(route))).EnumerateArray());
        Assert.False(await context.Set<InstallationGatewayConfiguration>().AnyAsync(x => x.JobId == f.Job));
    }

    [Theory]
    [InlineData("uav_setup_released")]
    [InlineData("uav_unmounted")]
    [InlineData("uav_inactive")]
    [InlineData("farm_inactive")]
    [InlineData("sensor_setup_released")]
    [InlineData("capability_demo")]
    [InlineData("firmware_changed")]
    [InlineData("installation_completed")]
    public async Task Provisioning_rechecks_current_scope_before_fetch_and_ack(string change)
    {
        var f = await Seed(); using var tech = await Login("phase9-tech@example.com");
        var humanPath = Path(f.Job, f.GatewaySerial);
        var view = await Data(await tech.GetAsync(humanPath));
        var saved = await Data(await tech.PutAsJsonAsync(humanPath, Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32())));
        var id = saved.GetProperty("id").GetInt32();
        int gatewayId; int nodeId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var registration = await db.GatewaySensorRegistrations.SingleAsync(x => x.SensorGatewayId == f.Gateway);
            gatewayId = registration.UavGatewayId; nodeId = registration.SensorNodeId;
            await db.InstallationJobs.Where(x => x.Id == f.Job).ExecuteUpdateAsync(x => x.SetProperty(j => j.Status, InstallationJobStatus.IN_PROGRESS));
        }
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IInstallationFieldRepository>();
            Assert.Single(await repository.SensorProvisioningAsync(gatewayId, 0, DateTimeOffset.UtcNow, default));
            Assert.Empty(await repository.SensorProvisioningAsync(gatewayId, id, DateTimeOffset.UtcNow, default));
        }
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            switch (change)
            {
                case "uav_setup_released":
                    await db.Set<InstallationDeviceSetup>().Where(x => x.GatewayId == gatewayId).ExecuteUpdateAsync(x => x.SetProperty(s => s.ReleasedAt, DateTimeOffset.UtcNow)); break;
                case "uav_unmounted":
                    await db.Gateways.Where(x => x.Id == gatewayId).ExecuteUpdateAsync(x => x.SetProperty(g => g.UavId, (int?)null)); break;
                case "uav_inactive":
                    var uavId = await db.Gateways.Where(x => x.Id == gatewayId).Select(x => x.UavId).SingleAsync();
                    await db.Uavs.Where(x => x.Id == uavId).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsActive, false)); break;
                case "farm_inactive":
                    var farmId = await db.InstallationJobs.Where(x => x.Id == f.Job).Select(x => x.InstallationRequest.FarmId).SingleAsync();
                    await db.Farms.Where(x => x.Id == farmId).ExecuteUpdateAsync(x => x.SetProperty(farm => farm.IsActive, false)); break;
                case "sensor_setup_released":
                    await db.Set<InstallationDeviceSetup>().Where(x => x.StockSerialId == f.SensorSerial).ExecuteUpdateAsync(x => x.SetProperty(s => s.ReleasedAt, DateTimeOffset.UtcNow)); break;
                case "capability_demo":
                    await db.Set<GatewayDriverReport>().Where(x => x.SourceGatewayId == f.Gateway).ExecuteUpdateAsync(x => x.SetProperty(r => r.DemoMode, true)); break;
                case "firmware_changed":
                    await db.Set<GatewayDriverReport>().Where(x => x.SourceGatewayId == f.Gateway).ExecuteUpdateAsync(x => x.SetProperty(r => r.FirmwareVersion, "different")); break;
                case "installation_completed":
                    await db.Set<InstallationTrip>().Where(x => x.JobId == f.Job).ExecuteUpdateAsync(x => x.SetProperty(t => t.InstallationCompletedAt, DateTimeOffset.UtcNow)); break;
            }
        }
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IInstallationFieldRepository>();
            Assert.Empty(await repository.SensorProvisioningAsync(gatewayId, 0, DateTimeOffset.UtcNow, default));
            var error = await Record.ExceptionAsync(() => repository.AcknowledgeSensorProvisioningAsync(gatewayId, id,
                new(1, saved.GetProperty("payloadHash").GetString()!, f.Gateway, nodeId, "APPLIED", null), DateTimeOffset.UtcNow, default));
            Assert.True(error is FarmMonitoring.Application.Common.ConflictException or FarmMonitoring.Application.Common.NotFoundException);
        }
        await using var verification = factory.Services.CreateAsyncScope();
        var context = verification.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.Set<SensorProvisioningReceipt>().AnyAsync(x => x.ConfigurationId == id));
        Assert.False(await context.Set<InstallationGatewayConfiguration>().AnyAsync(x => x.JobId == f.Job));
        Assert.False(await context.SensorChannels.AnyAsync(x => x.ChannelCode == "phase9_temperature"));
    }

    [Fact]
    public async Task Save_retry_history_and_concurrency_preserve_operational_bindings()
    {
        var f = await Seed(); using var tech = await Login("phase9-tech@example.com"); var path = Path(f.Job, f.GatewaySerial);
        var view = await Data(await tech.GetAsync(path)); var revision = view.GetProperty("jobRevision").GetInt32();
        Assert.True(view.GetProperty("canEdit").GetBoolean());
        string before;
        await using (var s = factory.Services.CreateAsyncScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            before = JsonSerializer.Serialize(await db.GatewaySensorRegistrations.AsNoTracking().Where(x => x.SensorGatewayId == f.Gateway).ToArrayAsync());
        }
        var input = Input(f.SensorSerial, revision);
        var responses = await Task.WhenAll(tech.PutAsJsonAsync(path, input), tech.PutAsJsonAsync(path, input));
        var first = await Data(responses[0]); var retry = await Data(responses[1]);
        Assert.Equal(first.GetProperty("id").GetInt32(), retry.GetProperty("id").GetInt32()); Assert.Equal("SAVED", first.GetProperty("status").GetString());
        Assert.Equal(1, first.GetProperty("version").GetInt32());
        view = await Data(await tech.GetAsync(path));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path, Input(f.SensorSerial, revision, interval: 70000))).StatusCode);
        var changes = await Task.WhenAll(new[] { 70000, 80000 }.Select(interval =>
            tech.PutAsJsonAsync(path, Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32(), 1, interval))));
        Assert.Single(changes, response => response.StatusCode == HttpStatusCode.Conflict);
        var second = await Data(Assert.Single(changes, response => response.IsSuccessStatusCode));
        Assert.Equal(2, second.GetProperty("version").GetInt32());
        Assert.Equal(2, (await Data(await tech.GetAsync(path))).GetProperty("history").GetArrayLength());
        await using var scope = factory.Services.CreateAsyncScope(); var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(before, JsonSerializer.Serialize(await context.GatewaySensorRegistrations.AsNoTracking().Where(x => x.SensorGatewayId == f.Gateway).ToArrayAsync()));
        Assert.False(await context.SensorChannels.AnyAsync(x => x.ChannelCode == "phase9_temperature"));
        Assert.False(await context.Set<InstallationGatewayConfiguration>().AnyAsync(x => x.JobId == f.Job));
        await context.Set<InstallationDeviceSetup>().Where(x => x.StockSerialId == f.GatewaySerial)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.ReleasedAt, DateTimeOffset.UtcNow));
        var archived = await Data(await tech.GetAsync(path));
        Assert.False(archived.GetProperty("canEdit").GetBoolean());
        Assert.Equal(2, archived.GetProperty("history").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await tech.PutAsJsonAsync(path, Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32(), 2))).StatusCode);
    }
    [Fact]
    public async Task Assignment_serial_capability_and_published_driver_are_enforced()
    {
        var f = await Seed(); using var tech = await Login("phase9-tech@example.com"); using var owner = await Login("owner@example.com");
        using var admin = await Login("admin@example.com"); using var anonymous = factory.CreateApiClient();
        var path = Path(f.Job, f.GatewaySerial); var view = await Data(await tech.GetAsync(path));
        var input = Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path, Input(int.MaxValue, input.ExpectedRevision))).StatusCode);
        await using (var s = factory.Services.CreateAsyncScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<GatewayDriverReport>().Where(x => x.SourceGatewayId == f.Gateway).ExecuteUpdateAsync(x => x.SetProperty(r => r.DemoMode, true));
        }
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path, input)).StatusCode);
        await using (var s = factory.Services.CreateAsyncScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<GatewayDriverReport>().Where(x => x.SourceGatewayId == f.Gateway).ExecuteUpdateAsync(x => x.SetProperty(r => r.DemoMode, false));
            await db.Set<SensorDriverDefinition>().Where(x => x.Id == f.Driver).ExecuteUpdateAsync(x => x.SetProperty(d => d.Status, "DEPRECATED"));
        }
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path, input)).StatusCode);
    }

    [Fact]
    public async Task Stale_versions_invalid_schema_wrong_zone_and_unassigned_technician_are_rejected()
    {
        var f = await Seed(); using var tech = await Login("phase9-tech@example.com");
        var path = Path(f.Job, f.GatewaySerial); var view = await Data(await tech.GetAsync(path));
        var input = Input(f.SensorSerial, view.GetProperty("jobRevision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path, input with { ExpectedRevision = int.MaxValue })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path, input with { ExpectedConfigurationVersion = 99 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PutAsJsonAsync(path, input with {
            Sensors = [input.Sensors[0] with { Configuration = JsonSerializer.Deserialize<JsonElement>("{\"pin\":4,\"enabled\":\"yes\"}") }] })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await db.Set<InstallationDeviceSetup>().SingleAsync(x => x.StockSerialId == f.SensorSerial);
        var otherZone = await db.Set<InstallationDeviceSetup>().Where(x => x.TripId == setup.TripId && x.ZoneId != null && x.ZoneId != setup.ZoneId).Select(x => x.ZoneId).FirstAsync();
        setup.ZoneId = otherZone; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path, input)).StatusCode);
        var job = await db.InstallationJobs.SingleAsync(x => x.Id == f.Job);
        job.TechnicianId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync(); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PutAsJsonAsync(path, input)).StatusCode);
        Assert.False(await db.Set<SensorConfigurationRevision>().AnyAsync(x => x.JobId == f.Job));
    }
}

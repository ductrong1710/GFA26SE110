using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class RentalEntitlementTests(ApiFactory factory)
{
    [Fact]
    public async Task InstallationTestDeadlineSurvivesNewContextsAndRejectsLateCompletion()
    {
        var fixture = await SeedMf01FarmGraphAsync();
        var at = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var request = Guid.NewGuid();
        int id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var attempt = new InstallationTestAttempt
            {
                InstallationJobId = fixture.JobId, FarmId = fixture.FarmId, TechnicianId = fixture.AdminId,
                Number = 1, ExecutionId = Guid.NewGuid(), PreparedAt = at, SnapshotJson = "{}"
            };
            db.Add(attempt);
            await db.SaveChangesAsync();
            id = attempt.Id;
        }
        async Task<bool> Transition(Func<InstallationTestAttempt, InstallationTestLifecycle, bool> operation)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await new InstallationTestAttemptStore(scope.ServiceProvider.GetRequiredService<AppDbContext>())
                .TransitionAsync(id, operation, default);
        }
        Assert.True(await Transition((_, lifecycle) => lifecycle.RecordFlightStart(at)));
        Assert.True(await Transition((_, lifecycle) => lifecycle.RecordFlightEnd(request, at)));
        var began = at.AddMinutes(5);
        Assert.False(await Transition((_, lifecycle) => lifecycle.ExpireSync(began)));
        Assert.True(await Transition((_, lifecycle) => lifecycle.BeginSync(request, began)));
        Assert.True(await Transition((_, lifecycle) => lifecycle.BeginSync(request, began.AddSeconds(60))));
        var due = began.AddSeconds(120);
        var outcomes = await Task.WhenAll(
            Transition((_, lifecycle) => lifecycle.ExpireSync(due)),
            Transition((_, lifecycle) => lifecycle.RecordVerifiedSyncOutcome(request, true, due)));
        Assert.True(outcomes[0]);
        Assert.False(outcomes[1]);
        Assert.True(await Transition((_, lifecycle) =>
        {
            Assert.Equal(InstallationTestState.RetryAvailable, lifecycle.State);
            Assert.Equal(0, lifecycle.RetriesUsed);
            Assert.InRange(Assert.Single(lifecycle.Requests).DeadlineAt!.Value, due.AddMilliseconds(-1), due);
            return true;
        }));
    }

    [Fact]
    public async Task Equipment_scope_upgrade_preserves_legacy_links_and_rejects_invalid_scope()
    {
        await using var isolated = new ApiFactory();
        await isolated.InitializeAsync();
        var fixture = await new RentalEntitlementTests(isolated).SeedMf01FarmGraphAsync();
        await using var scope = isolated.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261204061237_B913InstallationProposalPoint");
        await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());

        var line = await db.Set<ProposalLine>().AsNoTracking().SingleAsync(row => row.Id == fixture.ZoneALineId);
        var setup = await db.Set<InstallationDeviceSetup>().AsNoTracking().SingleAsync(row => row.Id == fixture.ZoneASetupId);
        Assert.NotNull(line.SurveyZoneId);
        Assert.Equal("ZONE", line.EquipmentScope);
        Assert.Equal(fixture.ZoneAId, setup.ZoneId);
        Assert.Equal(fixture.ZoneANodeId, setup.SensorNodeId);
        Assert.Equal("ZONE", setup.EquipmentScope);
        Assert.Equal(2, await db.Set<ElectronicRentalFarmSerial>().CountAsync(row => row.ElectronicRentalId == fixture.ElectronicRentalId));

        var invalidLine = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE proposal_lines SET equipment_scope = 'FARM' WHERE id = {line.Id}"));
        Assert.Equal("ck_proposal_line_equipment_scope", invalidLine.ConstraintName);
        var invalidSetup = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE installation_device_setups SET "EquipmentScope" = 'FARM', "ZoneId" = NULL, "FarmId" = {fixture.FarmId} WHERE "Id" = {setup.Id}"""));
        Assert.Equal("ck_installation_setup_equipment_scope", invalidSetup.ConstraintName);
    }

    [Fact]
    public async Task Collection_targets_keep_active_zone_b_when_zone_a_expires_and_node_is_offline()
    {
        var fixture = await SeedMf01FarmGraphAsync();
        int sensorGatewayAId, sensorGatewayBId;
        var now = DateTimeOffset.UtcNow;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var electronic = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == fixture.ElectronicRentalId);
            electronic.ActivatedAt = now;
            var zoneTermA = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ElectronicRentalId == fixture.ElectronicRentalId && x.ZoneId == fixture.ZoneAId);
            var zoneTermB = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ElectronicRentalId == fixture.ElectronicRentalId && x.ZoneId == fixture.ZoneBId);
            var nodeB = await db.SensorNodes.SingleAsync(x => x.Id == fixture.ZoneBNodeId);
            nodeB.Status = "OFFLINE";
            nodeB.LastSeenAt = now.AddDays(-14);
            Assert.True(nodeB.IsActive);

            var zoneBSerialId = await db.Set<InstallationDeviceSetup>().Where(x => x.SensorNodeId == fixture.ZoneBNodeId && x.ReleasedAt == null)
                .Select(x => x.StockSerialId).SingleAsync();
            var issuedZoneBSerial = await db.Set<InstallationStockSerial>().Include(x => x.Device).SingleAsync(x => x.Id == zoneBSerialId);
            var reportId = issuedZoneBSerial.ReportId;
            var tripId = await db.Set<InstallationTrip>().Where(x => x.JobId == fixture.JobId).Select(x => x.Id).SingleAsync();
            var gatewayA = new Gateway { Code = "MF01-SG-A-" + Guid.NewGuid().ToString("N"), Name = "Expired Zone Gateway", GatewayType = "SENSOR_GATEWAY", Status = "READY", IsActive = true, CreatedAt = now };
            var gatewayB = new Gateway { Code = "MF01-SG-B-" + Guid.NewGuid().ToString("N"), Name = "Active Zone Gateway", GatewayType = "SENSOR_GATEWAY", Status = "READY", IsActive = true, CreatedAt = now };
            db.Gateways.AddRange(gatewayA, gatewayB);
            await db.SaveChangesAsync();

            var inventoryA = new InventoryDevice { ProductId = issuedZoneBSerial.Device.ProductId, StockImportId = issuedZoneBSerial.Device.StockImportId,
                DeviceCode = "MF01-SG-A-SERIAL-" + Guid.NewGuid().ToString("N"), Status = InventoryDeviceStatus.Issued };
            var inventoryB = new InventoryDevice { ProductId = issuedZoneBSerial.Device.ProductId, StockImportId = issuedZoneBSerial.Device.StockImportId,
                DeviceCode = "MF01-SG-B-SERIAL-" + Guid.NewGuid().ToString("N"), Status = InventoryDeviceStatus.Issued };
            db.Set<InventoryDevice>().AddRange(inventoryA, inventoryB);
            await db.SaveChangesAsync();
            var serialA = new InstallationStockSerial { ReportId = reportId, InventoryDeviceId = inventoryA.Id, ProposalLineId = fixture.ZoneALineId };
            var serialB = new InstallationStockSerial { ReportId = reportId, InventoryDeviceId = inventoryB.Id, ProposalLineId = issuedZoneBSerial.ProposalLineId };
            db.Set<InstallationStockSerial>().AddRange(serialA, serialB);
            await db.SaveChangesAsync();
            var setupA = new InstallationDeviceSetup { StockSerialId = serialA.Id, TripId = tripId, ZoneId = fixture.ZoneAId,
                GatewayId = gatewayA.Id, Latitude = 0, Longitude = 0, FunctionalCheck = true, ConfiguredAt = now };
            var setupB = new InstallationDeviceSetup { StockSerialId = serialB.Id, TripId = tripId, ZoneId = fixture.ZoneBId,
                GatewayId = gatewayB.Id, Latitude = 0, Longitude = 0, FunctionalCheck = true, ConfiguredAt = now };
            db.Set<InstallationDeviceSetup>().AddRange(setupA, setupB);
            await db.SaveChangesAsync();
            db.Set<RentalInstalledSerial>().AddRange(
                new RentalInstalledSerial { RentalZoneId = zoneTermA.Id, SetupId = setupA.Id },
                new RentalInstalledSerial { RentalZoneId = zoneTermB.Id, SetupId = setupB.Id });
            db.GatewaySensorRegistrations.AddRange(
                new GatewaySensorRegistration { UavGatewayId = fixture.GatewayId, SensorGatewayId = gatewayA.Id,
                    SensorNodeId = fixture.ZoneANodeId, RegisteredAt = now.AddDays(-1), RegisteredByUserId = fixture.AdminId },
                new GatewaySensorRegistration { UavGatewayId = fixture.GatewayId, SensorGatewayId = gatewayB.Id,
                    SensorNodeId = fixture.ZoneBNodeId, RegisteredAt = now.AddDays(-1), RegisteredByUserId = fixture.AdminId });
            await db.SaveChangesAsync();
            sensorGatewayAId = gatewayA.Id;
            sensorGatewayBId = gatewayB.Id;
        }

        await factory.SeedDeviceCredentialAsync(fixture.GatewayId);
        using var device = factory.CreateApiClient();
        device.DefaultRequestHeaders.Add("X-Gateway-Code", await GetGatewayCodeAsync(fixture.GatewayId));
        device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        using var response = await device.GetAsync($"/api/device/gateways/{fixture.GatewayId}/collection-targets");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var targets = body.GetProperty("data").EnumerateArray().ToArray();
        var target = Assert.Single(targets);
        Assert.Equal(sensorGatewayBId, target.GetProperty("sensorGatewayId").GetInt32());
        Assert.Equal(fixture.ZoneBNodeId, target.GetProperty("sensorNodeId").GetInt32());
        Assert.DoesNotContain(targets, x => x.GetProperty("sensorGatewayId").GetInt32() == sensorGatewayAId);

        string zoneACode, zoneBCode;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            zoneACode = await db.SensorNodes.Where(x => x.Id == fixture.ZoneANodeId).Select(x => x.DeviceCode).SingleAsync();
            zoneBCode = await db.SensorNodes.Where(x => x.Id == fixture.ZoneBNodeId).Select(x => x.DeviceCode).SingleAsync();
            var typeId = await db.SensorChannels.Where(x => x.Id == fixture.ZoneBChannelId).Select(x => x.SensorTypeId).SingleAsync();
            var zoneBTermId = await db.Set<ElectronicRentalZone>().Where(x =>
                x.ElectronicRentalId == fixture.ElectronicRentalId && x.ZoneId == fixture.ZoneBId).Select(x => x.Id).SingleAsync();
            var pendingSupplement = new RentalSupplement { RentalZoneId = zoneBTermId, OwnerId = fixture.OwnerId,
                Status = RentalSupplementStatus.Submitted, CreatedAt = now };
            db.Set<RentalSupplement>().Add(pendingSupplement);
            await db.SaveChangesAsync();
            db.SensorChannels.Add(new SensorChannel { SensorNodeId = fixture.ZoneBNodeId, SensorTypeId = typeId,
                ChannelCode = "pending", PendingRentalSupplementId = pendingSupplement.Id, CreatedAt = now });
            await db.SaveChangesAsync();
        }
        var sampleAt = DateTimeOffset.UtcNow.AddSeconds(-5);
        var sync = await device.PostAsJsonAsync($"/api/device/gateways/{fixture.GatewayId}/sync", new
        {
            batchKey = "mf01-expired-and-active-zones",
            records = new[]
            {
                new { sensorNodeCode = zoneACode, channelCode = "A", sourceRecordKey = "expired-zone-a", value = 11m, measuredAt = sampleAt, collectedAt = sampleAt },
                new { sensorNodeCode = zoneBCode, channelCode = "B", sourceRecordKey = "active-zone-b", value = 22m, measuredAt = sampleAt, collectedAt = sampleAt },
                new { sensorNodeCode = zoneBCode, channelCode = "pending", sourceRecordKey = "active-zone-pending-channel", value = 33m, measuredAt = sampleAt, collectedAt = sampleAt }
            }
        });
        Assert.Equal(System.Net.HttpStatusCode.OK, sync.StatusCode);
        var synced = (await sync.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, synced.GetProperty("accepted").GetInt32());
        Assert.Equal(2, synced.GetProperty("rejected").GetInt32());
        Assert.Equal("REJECTED", synced.GetProperty("records")[0].GetProperty("status").GetString());
        Assert.Equal("ACCEPTED", synced.GetProperty("records")[1].GetProperty("status").GetString());
        Assert.Equal("REJECTED", synced.GetProperty("records")[2].GetProperty("status").GetString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.SensorReadings.AnyAsync(x => x.SourceRecordKey == "expired-zone-a"));
        Assert.False(await db.SensorReadings.AnyAsync(x => x.SourceRecordKey == "active-zone-pending-channel"));
            Assert.True(await db.SensorReadings.AnyAsync(x => x.SourceRecordKey == "active-zone-b" &&
                x.Purpose == SensorReadingPurpose.Operational));
        }

        using var owner = factory.CreateApiClient();
        var login = await owner.PostAsJsonAsync("/api/auth/login", new { email = "owner@example.com", password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var start = DateTimeOffset.UtcNow.AddMinutes(5);
        var mission = new
        {
            name = "Active zone despite offline sensor", farmId = fixture.FarmId, zoneId = fixture.ZoneBId,
            uavId = fixture.UavId, gatewayId = fixture.GatewayId,
            targetAssignments = new[] { new { sensorNodeId = fixture.ZoneBNodeId, waypointSequenceNo = 1, sequenceNo = 1 } },
            waypoints = new[] { new { sequenceNo = 1, latitude = 10.1m, longitude = 106.2m, altitudeM = 10m } }
        };
        var created = await owner.PostAsJsonAsync("/api/missions", mission);
        Assert.Equal(System.Net.HttpStatusCode.Created, created.StatusCode);
        var missionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        using var scheduled = await owner.PostAsJsonAsync($"/api/missions/{missionId}/schedule",
            new { scheduledStartAt = start, scheduledEndAt = start.AddMinutes(10) });
        Assert.Equal(System.Net.HttpStatusCode.OK, scheduled.StatusCode);
    }

    private async Task<string> GetGatewayCodeAsync(int gatewayId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Gateways
            .Where(x => x.Id == gatewayId).Select(x => x.Code).SingleAsync();
    }

    [Fact]
    public async Task Activated_mf01_farm_assets_outlive_zone_terms_but_remain_bounded_by_main_contract()
    {
        var fixture = await SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<IRentalEntitlementService>();
        var now = DateTimeOffset.UtcNow;

        async Task<RentalEntitlementDecision> Check(RentalEntitlementResource resource, int id, int farmId, DateTimeOffset at) =>
            await service.AuthorizeAsync(new(farmId, fixture.OwnerId, resource, id, null, at));

        var notActivatedUav = await Check(RentalEntitlementResource.Uav, fixture.UavId, fixture.FarmId, now);
        var notActivatedGateway = await Check(RentalEntitlementResource.UavGateway, fixture.GatewayId, fixture.FarmId, now);
        Assert.False(notActivatedUav.Allowed);
        Assert.False(notActivatedGateway.Allowed);

        await db.Set<ElectronicRental>().Where(x => x.Id == fixture.ElectronicRentalId)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.ActivatedAt, now));

        var farmUav = await Check(RentalEntitlementResource.Uav, fixture.UavId, fixture.FarmId, now);
        var farmGateway = await Check(RentalEntitlementResource.UavGateway, fixture.GatewayId, fixture.FarmId, now);
        var storedContractEnd = fixture.ContractEnd.AddTicks(-(fixture.ContractEnd.Ticks % 10));
        Assert.True(farmUav.Allowed, farmUav.ReasonCode);
        Assert.True(farmGateway.Allowed, farmGateway.ReasonCode);
        Assert.Equal(RentalEntitlementSource.Mf01, farmUav.Source);
        Assert.Equal(RentalEntitlementSource.Mf01, farmGateway.Source);
        Assert.Null(farmUav.ZoneId);
        Assert.Equal(storedContractEnd, farmUav.EffectiveUntil);
        Assert.Equal(storedContractEnd, farmGateway.EffectiveUntil);

        var expiredZoneNode = await service.AuthorizeAsync(new(fixture.FarmId, fixture.OwnerId,
            RentalEntitlementResource.SensorNode, fixture.ZoneANodeId, fixture.ZoneAId, now));
        var activeZoneNode = await service.AuthorizeAsync(new(fixture.FarmId, fixture.OwnerId,
            RentalEntitlementResource.SensorNode, fixture.ZoneBNodeId, fixture.ZoneBId, now));
        var activeZoneChannel = await service.AuthorizeAsync(new(fixture.FarmId, fixture.OwnerId,
            RentalEntitlementResource.SensorChannel, fixture.ZoneBChannelId, fixture.ZoneBId, now));
        Assert.False(expiredZoneNode.Allowed);
        Assert.True(activeZoneNode.Allowed, activeZoneNode.ReasonCode);
        Assert.True(activeZoneChannel.Allowed, activeZoneChannel.ReasonCode);

        // A legacy assignment on the same MF01-owned sensor cannot extend the expired Zone term.
        db.InstallationDeviceAllocations.Add(new InstallationDeviceAllocation
        {
            JobId = fixture.JobId, ProposalLineId = fixture.ZoneALineId, SensorNodeId = fixture.ZoneANodeId,
            Code = "MF01-LEGACY-SENSOR", Name = "Legacy overlap", AllocatedByUserId = fixture.AdminId,
            AllocatedAt = now
        });
        await db.SaveChangesAsync();
        var legacyAllocationId = await db.InstallationDeviceAllocations.Where(x => x.Code == "MF01-LEGACY-SENSOR")
            .Select(x => x.Id).SingleAsync();
        db.RentalDeviceAssignments.Add(new RentalDeviceAssignment
        {
            ContractId = fixture.ContractId, InstallationAllocationId = legacyAllocationId,
            SensorNodeId = fixture.ZoneANodeId, Code = "MF01-LEGACY-SENSOR", Name = "Legacy overlap",
            InstallationLocation = "Zone A"
        });
        await db.SaveChangesAsync();
        var legacyCannotExtendMf01 = await service.AuthorizeAsync(new(fixture.FarmId, fixture.OwnerId,
            RentalEntitlementResource.SensorNode, fixture.ZoneANodeId, fixture.ZoneAId, now));
        Assert.False(legacyCannotExtendMf01.Allowed);
        Assert.Equal("RENTAL_NOT_EFFECTIVE", legacyCannotExtendMf01.ReasonCode);

        // Release the Zone A sensor serial and setup; the Farm UAV assets stay listed and entitled.
        await db.Set<InstallationDeviceSetup>().Where(x => x.Id == fixture.ZoneASetupId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.ReleasedAt, now));
        await db.Set<InstallationStockSerial>().Where(x => x.Id == fixture.ZoneASerialId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.ReleasedAt, now));
        await db.Set<InventoryDevice>().Where(x => x.Id == fixture.ZoneAInventoryDeviceId)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.Status, InventoryDeviceStatus.Available));

        var equipment = new EquipmentRepository(db);
        var listedUav = await equipment.ListUavsAsync(new PageQuery { Page = 1, PageSize = 100 }, fixture.OwnerId, now, default);
        var listedGateways = await equipment.ListGatewaysAsync(new GatewayQuery { Page = 1, PageSize = 100, GatewayType = "UAV_GATEWAY" }, fixture.OwnerId, now, default);
        Assert.Contains(listedUav.Items, x => x.Id == fixture.UavId && x.Rental?.EndAt == storedContractEnd);
        Assert.Contains(listedGateways.Items, x => x.Id == fixture.GatewayId && x.Rental?.EndAt == storedContractEnd);
        Assert.True((await Check(RentalEntitlementResource.Uav, fixture.UavId, fixture.FarmId, now)).Allowed);
        Assert.True((await Check(RentalEntitlementResource.UavGateway, fixture.GatewayId, fixture.FarmId, now)).Allowed);

        var wrongFarm = await Check(RentalEntitlementResource.Uav, fixture.UavId, fixture.OtherFarmId, now);
        Assert.False(wrongFarm.Allowed);
        Assert.Equal("RESOURCE_FARM_MISMATCH", wrongFarm.ReasonCode);

        // Zone B remains active after the main contract ends; it must not extend Farm assets.
        var afterMainContract = fixture.ContractEnd.AddTicks(1);
        Assert.True(fixture.ZoneBEnd > afterMainContract);
        var expiredUav = await Check(RentalEntitlementResource.Uav, fixture.UavId, fixture.FarmId, afterMainContract);
        var expiredGateway = await Check(RentalEntitlementResource.UavGateway, fixture.GatewayId, fixture.FarmId, afterMainContract);
        Assert.False(expiredUav.Allowed);
        Assert.False(expiredGateway.Allowed);

        // Even an active child Zone term cannot resurrect Farm assets or extend the main contract.
        await db.Set<RentalContract>().Where(x => x.Id == fixture.ContractId)
            .ExecuteUpdateAsync(x => x.SetProperty(c => c.EndAt, now.AddHours(-1)));
        await db.Set<ElectronicRentalZone>().Where(x => x.ElectronicRentalId == fixture.ElectronicRentalId && x.ZoneId == fixture.ZoneAId)
            .ExecuteUpdateAsync(x => x.SetProperty(z => z.EndsAt, now.AddDays(30)));
        Assert.True(fixture.ZoneBEnd > now);
        Assert.False((await Check(RentalEntitlementResource.Uav, fixture.UavId, fixture.FarmId, now)).Allowed);
        Assert.False((await Check(RentalEntitlementResource.UavGateway, fixture.GatewayId, fixture.FarmId, now)).Allowed);
        Assert.False((await service.AuthorizeAsync(new(fixture.FarmId, fixture.OwnerId,
            RentalEntitlementResource.SensorNode, fixture.ZoneBNodeId, fixture.ZoneBId, now))).Allowed);
        var afterExpiryUavs = await equipment.ListUavsAsync(new PageQuery { Page = 1, PageSize = 100 }, fixture.OwnerId, now, default);
        var afterExpiryGateways = await equipment.ListGatewaysAsync(new GatewayQuery { Page = 1, PageSize = 100, GatewayType = "UAV_GATEWAY" }, fixture.OwnerId, now, default);
        Assert.DoesNotContain(afterExpiryUavs.Items, x => x.Id == fixture.UavId);
        Assert.DoesNotContain(afterExpiryGateways.Items, x => x.Id == fixture.GatewayId);
        await Assert.ThrowsAsync<AccessDeniedException>(() => equipment.ReadRentalAsync(fixture.GatewayId, false, fixture.OwnerId, now, default));
    }

    internal async Task<Mf01Fixture> SeedMf01FarmGraphAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ownerId = await db.Users.Where(x => x.Email == factory.SeedOwnerEmail).Select(x => x.Id).SingleAsync();
        var engineerId = await db.Users.Where(x => x.Email == factory.SeedEngineerEmail).Select(x => x.Id).SingleAsync();
        var adminId = await db.Users.Where(x => x.Email == factory.SeedAdminEmail).Select(x => x.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var contractEnd = now.AddDays(45);
        var zoneAEnd = now.AddDays(-1);
        var zoneBEnd = now.AddDays(180);
        var farm = new Farm { Name = "MF01-Farm-" + Guid.NewGuid().ToString("N"), CreatedAt = now };
        var otherFarm = new Farm { Name = "MF01-Other-" + Guid.NewGuid().ToString("N"), CreatedAt = now };
        var zoneA = new Zone { Farm = farm, Name = "Zone A", CreatedAt = now };
        var zoneB = new Zone { Farm = farm, Name = "Zone B", CreatedAt = now };
        var consultation = new Consultation
        {
            CustomerName = "MF01 test", Phone = "0901234567", FarmLocation = "Remote farm", ServiceNeed = "Monitoring",
            Content = "MF01 entitlement integration", Status = ConsultationStatus.COMPLETED, Farm = farm,
            OwnerId = ownerId, EngineerId = engineerId, CreatedAt = now
        };
        var survey = new FarmSurvey
        {
            Consultation = consultation, EngineerId = engineerId, Revision = 1, FarmName = farm.Name,
            FarmLocation = "Remote", MonitoringNeeds = "Sensor monitoring", CreatedAt = now
        };
        var surveyZoneA = new SurveyZone { Survey = survey, Name = "Zone A", InstallationLocation = "A" };
        var surveyZoneB = new SurveyZone { Survey = survey, Name = "Zone B", InstallationLocation = "B" };
        var proposal = new DeviceProposal
        {
            Consultation = consultation, Survey = survey, Revision = 1, CreatedByUserId = engineerId,
            RentalMonths = 2, CreatedAt = now, Status = ProposalStatus.SUBMITTED
        };
        var lineA = new ProposalLine { Proposal = proposal, SurveyZone = surveyZoneA, DeviceType = "SENSOR", Quantity = 1, InstallationLocation = "A" };
        var lineB = new ProposalLine { Proposal = proposal, SurveyZone = surveyZoneB, DeviceType = "SENSOR", Quantity = 1, InstallationLocation = "B" };
        proposal.Lines.AddRange([lineA, lineB]);
        var request = new InstallationRequest
        {
            Proposal = proposal, Farm = farm, OwnerId = ownerId, SubmittedByUserId = engineerId,
            Status = InstallationRequestStatus.APPROVED, SubmittedAt = now
        };
        var job = new InstallationJob
        {
            InstallationRequest = request, TechnicianId = adminId, ScheduledAt = now,
            ScheduledEndAt = now.AddHours(4), Status = InstallationJobStatus.APPROVED, CreatedAt = now
        };
        db.InstallationJobs.Add(job);
        db.UserFarms.AddRange(new UserFarm { Farm = farm, UserId = ownerId, CreatedAt = now },
            new UserFarm { Farm = otherFarm, UserId = ownerId, CreatedAt = now });
        db.Zones.AddRange(zoneA, zoneB);
        db.SensorTypes.Add(new SensorType { Code = "MF01-" + Guid.NewGuid().ToString("N"), Name = "Test sensor" });
        var sensorType = db.SensorTypes.Local.Last();
        var nodeA = new SensorNode { Zone = zoneA, DeviceCode = "MF01-A-" + Guid.NewGuid().ToString("N"), Name = "Node A", Status = "READY", CreatedAt = now };
        var nodeB = new SensorNode { Zone = zoneB, DeviceCode = "MF01-B-" + Guid.NewGuid().ToString("N"), Name = "Node B", Status = "READY", CreatedAt = now };
        var channelA = new SensorChannel { SensorNode = nodeA, SensorType = sensorType, ChannelCode = "A", CreatedAt = now };
        var channelB = new SensorChannel { SensorNode = nodeB, SensorType = sensorType, ChannelCode = "B", CreatedAt = now };
        var uav = new Uav { Code = "MF01-UAV-" + Guid.NewGuid().ToString("N")[..8], Name = "Farm UAV", Status = "READY", IsActive = true, CreatedAt = now };
        var gateway = new Gateway { Code = "MF01-GW-" + Guid.NewGuid().ToString("N")[..8], Name = "UAV Gateway", GatewayType = "UAV_GATEWAY", Status = "READY", IsActive = true, CreatedAt = now };
        db.SensorNodes.AddRange(nodeA, nodeB);
        db.SensorChannels.AddRange(channelA, channelB);
        db.Uavs.Add(uav);
        db.Gateways.Add(gateway);
        await db.SaveChangesAsync();

        var hold = new RentalStockHold { DeviceProposalId = proposal.Id, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now, ConfirmedAt = now };
        db.Set<RentalStockHold>().Add(hold);
        await db.SaveChangesAsync();
        var payment = new PayOsTransaction
        {
            OrderCode = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), PaymentType = "RENTAL_DEPOSIT", RentalProposalId = proposal.Id,
            RentalStockHoldId = hold.Id, AmountVnd = 1000, CheckoutUrl = "fixture", Status = "SUCCEEDED", CreatedAt = now,
            ExpiresAt = now.AddDays(1), PaidAt = now, CreatedBy = adminId
        };
        db.Set<PayOsTransaction>().Add(payment);

        var product = new InventoryDeviceType { Title = "MF01 fixture device", Active = true };
        var stockImport = new StockImport { ActorId = adminId, CreatedAt = now };
        db.Set<InventoryDeviceType>().Add(product);
        db.Set<StockImport>().Add(stockImport);
        await db.SaveChangesAsync();

        var inventory = Enumerable.Range(0, 4).Select(i => new InventoryDevice
        {
            ProductId = product.Id, StockImportId = stockImport.Id, DeviceCode = "MF01-STOCK-" + Guid.NewGuid().ToString("N"),
            ImportDate = DateOnly.FromDateTime(now.UtcDateTime), Status = InventoryDeviceStatus.Issued
        }).ToArray();
        db.Set<InventoryDevice>().AddRange(inventory);
        await db.SaveChangesAsync();

        var contract = new RentalContract
        {
            InstallationJobId = job.Id, FarmId = farm.Id, OwnerId = ownerId, StartAt = now.AddDays(-1),
            EndAt = contractEnd, Status = RentalStatus.ACTIVE, CreatedAt = now
        };
        db.RentalContracts.Add(contract);
        var trip = new InstallationTrip { JobId = job.Id, Number = 1, TechnicianId = adminId, PlanJson = "{}" };
        db.Set<InstallationTrip>().Add(trip);
        await db.SaveChangesAsync();

        var electronic = new ElectronicRental
        {
            ProposalId = proposal.Id, DepositTransactionId = payment.Id, RentalVnd = 1000, DepositVnd = 1000,
            CropFlexVnd = 0, BalanceVnd = 0, SnapshotJson = "{}", RequestId = request.Id,
            RentalContractId = contract.Id, CreatedAt = now, ActivatedAt = null
        };
        var zoneTermA = new ElectronicRentalZone
        {
            Rental = electronic, ZoneId = zoneA.Id, SurveyZoneId = surveyZoneA.Id, Months = 1,
            StartsAt = now.AddMonths(-1), EndsAt = zoneAEnd
        };
        var zoneTermB = new ElectronicRentalZone
        {
            Rental = electronic, ZoneId = zoneB.Id, SurveyZoneId = surveyZoneB.Id, Months = 6,
            StartsAt = now.AddMonths(-1), EndsAt = zoneBEnd
        };
        db.Set<ElectronicRental>().Add(electronic);
        db.Set<ElectronicRentalZone>().AddRange(zoneTermA, zoneTermB);
        var report = new InstallationStockReport
        {
            JobId = job.Id, HoldId = hold.Id, TechnicianId = adminId, Version = 1,
            TripId = trip.Id, Status = InstallationStockReportStatus.Approved
        };
        db.Set<InstallationStockReport>().Add(report);
        await db.SaveChangesAsync();

        var serials = new[]
        {
            new InstallationStockSerial { ReportId = report.Id, InventoryDeviceId = inventory[0].Id, ProposalLineId = lineA.Id },
            new InstallationStockSerial { ReportId = report.Id, InventoryDeviceId = inventory[1].Id, ProposalLineId = lineA.Id },
            new InstallationStockSerial { ReportId = report.Id, InventoryDeviceId = inventory[2].Id, ProposalLineId = lineA.Id },
            new InstallationStockSerial { ReportId = report.Id, InventoryDeviceId = inventory[3].Id, ProposalLineId = lineB.Id }
        };
        db.Set<InstallationStockSerial>().AddRange(serials);
        await db.SaveChangesAsync();
        var setups = new[]
        {
            new InstallationDeviceSetup { StockSerialId = serials[0].Id, TripId = trip.Id, ZoneId = zoneA.Id, SensorNodeId = nodeA.Id, Latitude = 0, Longitude = 0, FunctionalCheck = true, ConfiguredAt = now },
            new InstallationDeviceSetup { StockSerialId = serials[1].Id, TripId = trip.Id, ZoneId = zoneA.Id, UavId = uav.Id, Latitude = 0, Longitude = 0, FunctionalCheck = true, ConfiguredAt = now },
            new InstallationDeviceSetup { StockSerialId = serials[2].Id, TripId = trip.Id, ZoneId = zoneA.Id, GatewayId = gateway.Id, Latitude = 0, Longitude = 0, FunctionalCheck = true, ConfiguredAt = now },
            new InstallationDeviceSetup { StockSerialId = serials[3].Id, TripId = trip.Id, ZoneId = zoneB.Id, SensorNodeId = nodeB.Id, Latitude = 0, Longitude = 0, FunctionalCheck = true, ConfiguredAt = now }
        };
        db.Set<InstallationDeviceSetup>().AddRange(setups);
        await db.SaveChangesAsync();
        db.Set<InstallationChannelBinding>().AddRange(
            new InstallationChannelBinding { SetupId = setups[0].Id, SensorChannelId = channelA.Id },
            new InstallationChannelBinding { SetupId = setups[3].Id, SensorChannelId = channelB.Id });
        db.Set<RentalInstalledSerial>().AddRange(
            new RentalInstalledSerial { RentalZoneId = zoneTermA.Id, SetupId = setups[0].Id },
            new RentalInstalledSerial { RentalZoneId = zoneTermB.Id, SetupId = setups[3].Id });
        db.Set<ElectronicRentalFarmSerial>().AddRange(
            new ElectronicRentalFarmSerial { ElectronicRentalId = electronic.Id, SetupId = setups[1].Id },
            new ElectronicRentalFarmSerial { ElectronicRentalId = electronic.Id, SetupId = setups[2].Id });
        await db.SaveChangesAsync();

        return new(farm.Id, otherFarm.Id, ownerId, adminId, contract.Id, contractEnd, zoneA.Id, zoneB.Id, zoneBEnd,
            lineA.Id, job.Id, electronic.Id, uav.Id, gateway.Id, nodeA.Id, nodeB.Id, channelB.Id,
            serials[0].Id, inventory[0].Id, setups[0].Id);
    }

    internal sealed record Mf01Fixture(int FarmId, int OtherFarmId, int OwnerId, int AdminId, int ContractId,
        DateTimeOffset ContractEnd, int ZoneAId, int ZoneBId, DateTimeOffset ZoneBEnd, int ZoneALineId, int JobId,
        int ElectronicRentalId, int UavId, int GatewayId, int ZoneANodeId, int ZoneBNodeId, int ZoneBChannelId,
        int ZoneASerialId, int ZoneAInventoryDeviceId, int ZoneASetupId);

    [Fact]
    public async Task Legacy_farm_contract_authorizes_assigned_uav_and_gateway_but_gateway_link_alone_does_not()
    {
        int farmId;
        int ownerId;
        int uavId;
        int gatewayId;
        int linkedOnlyGatewayId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ownerId = await db.Users.Where(x => x.Email == "owner@example.com").Select(x => x.Id).SingleAsync();
            var now = DateTimeOffset.UtcNow;
            var farm = new Farm { Name = "Entitlement-" + Guid.NewGuid().ToString("N"), CreatedAt = now };
            var uav = new Uav { Code = "ENT-UAV-" + Guid.NewGuid().ToString("N")[..8], Name = "Farm UAV", Status = "READY", IsActive = true, CreatedAt = now };
            var gateway = new Gateway { Code = "ENT-GW-" + Guid.NewGuid().ToString("N")[..8], Name = "UAV Gateway", GatewayType = "UAV_GATEWAY", Status = "READY", IsActive = true, CreatedAt = now };
            var linkedOnly = new Gateway { Code = "ENT-LINK-" + Guid.NewGuid().ToString("N")[..8], Name = "Linked only", GatewayType = "UAV_GATEWAY", Status = "READY", IsActive = true, CreatedAt = now };
            db.Farms.Add(farm);
            db.Uavs.Add(uav);
            db.Gateways.AddRange(gateway, linkedOnly);
            await db.SaveChangesAsync();
            farmId = farm.Id;
            uavId = uav.Id;
            gatewayId = gateway.Id;
            linkedOnlyGatewayId = linkedOnly.Id;
            linkedOnly.UavId = uavId;
            db.UserFarms.Add(new UserFarm { FarmId = farmId, UserId = ownerId, CreatedAt = now });
            await db.SaveChangesAsync();
        }

        await factory.SeedRentalAsync(farmId, uavId, gatewayId);
        await using var serviceScope = factory.Services.CreateAsyncScope();
        var service = serviceScope.ServiceProvider.GetRequiredService<IRentalEntitlementService>();
        var at = DateTimeOffset.UtcNow;

        var uavDecision = await service.AuthorizeAsync(new(farmId, ownerId, RentalEntitlementResource.Uav, uavId, null, at));
        var gatewayDecision = await service.AuthorizeAsync(new(farmId, ownerId, RentalEntitlementResource.UavGateway, gatewayId, null, at));
        var linkedOnlyDecision = await service.AuthorizeAsync(new(farmId, ownerId, RentalEntitlementResource.UavGateway, linkedOnlyGatewayId, null, at));

        Assert.True(uavDecision.Allowed, uavDecision.ReasonCode);
        Assert.Equal(RentalEntitlementSource.Mf02, uavDecision.Source);
        Assert.True(gatewayDecision.Allowed, gatewayDecision.ReasonCode);
        Assert.Equal(RentalEntitlementSource.Mf02, gatewayDecision.Source);
        Assert.False(linkedOnlyDecision.Allowed);
    }
}

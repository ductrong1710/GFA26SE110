using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class RentalRetrievalTests
{
    [Fact]
    public async Task Upgrade_from_B97_keeps_existing_installation_trip_rental_and_readings()
    {
        // A second application startup after migration publishes system-owned
        // firmware that correctly prevents downgrade to the B97 checkpoint.
        await using var fixture = await Scenario.CreateAsync(migrationOnly: true);
        await fixture.WithDb(async db =>
        {
            var f = fixture.Farm;
            var installationTripId = await db.Set<InstallationTrip>().Where(x => x.JobId == f.JobId).Select(x => x.Id).SingleAsync();
            var oldExpiry = await db.Set<ElectronicRentalZone>().Where(x => x.ZoneId == f.ZoneAId).Select(x => x.EndsAt).SingleAsync();
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261207100000_B97ElectronicRentalRenewals");
            await migrator.MigrateAsync();
            var trip = await db.Set<InstallationTrip>().AsNoTracking().SingleAsync(x => x.Id == installationTripId);
            Assert.Equal(f.JobId, trip.JobId);
            Assert.Null(trip.RentalRetrievalId);
            Assert.Equal(oldExpiry, await db.Set<ElectronicRentalZone>().Where(x => x.ZoneId == f.ZoneAId).Select(x => x.EndsAt).SingleAsync());
            Assert.True(await db.SensorReadings.AnyAsync(x => x.SourceRecordKey == "b98-history"));
            Assert.Empty(await db.Set<RentalZoneRetrieval>().ToArrayAsync());
        });
    }

    [Theory]
    [InlineData("Removed", "Available", RentalRetrievalStatus.Completed, InventoryDeviceStatus.Available)]
    [InlineData("Damaged", "WaitingRepair", RentalRetrievalStatus.Completed, InventoryDeviceStatus.WaitingRepair)]
    [InlineData("Missing", null, RentalRetrievalStatus.Incomplete, InventoryDeviceStatus.Issued)]
    [InlineData("Unable", null, RentalRetrievalStatus.Incomplete, InventoryDeviceStatus.Issued)]
    public async Task Zone_retrieval_preserves_Farm_equipment_and_only_inspection_changes_stock(string outcome, string? inspection,
        RentalRetrievalStatus result, InventoryDeviceStatus stockStatus)
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        var rental = f.ElectronicRentalId;
        using var admin = await fixture.LoginAsync("admin@example.com");
        using var owner = await fixture.LoginAsync("owner@example.com");
        using var tech = await fixture.LoginAsync(fixture.TechnicianEmail);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/rental-retrievals")).StatusCode);
        var dashboard = await ReadAsync(await admin.GetAsync("/api/rental-retrievals"));
        Assert.Single(dashboard.GetProperty("candidates").EnumerateArray());
        var scope = await fixture.WithRepo(repo => repo.PreviewAsync(rental, f.AdminId, default));
        Assert.Equal(f.ZoneASetupId, Assert.Single(scope.Eligible).SetupId);
        Assert.Equal(2, scope.Protected.Count(x => x.ZoneId is null));
        Assert.Contains(scope.Protected, x => x.ZoneId == f.ZoneBId);
        var id = await fixture.ScheduleAsync(f.ZoneAId);
        var path = "/api/rental-retrievals/" + id;
        Assert.Single((await ReadAsync(await tech.GetAsync("/api/rental-retrievals"))).GetProperty("trips").EnumerateArray());
        var row = await fixture.View(id);
        Assert.Equal(15, row.Plan.PreparationMinutes);
        Assert.Equal(1500, row.Plan.OutboundSeconds);
        Assert.Equal(1200, row.Plan.ReturnSeconds);
        await Assert.ThrowsAsync<ConflictException>(() => fixture.WithRenewal(repo =>
            repo.CreateAsync(f.AdminId, rental, new(f.ZoneAId, 0, 5, "Đã liên hệ chủ thuê."), default)));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/actions/depart", new { row.Revision })).StatusCode);
        await fixture.ArriveAndStartAsync(id);
        await Assert.ThrowsAsync<ConflictException>(() => fixture.WithRenewal(repo =>
            repo.CreateAsync(f.AdminId, rental, new(f.ZoneAId, 0, 5, "Đã liên hệ chủ thuê."), default)));
        row = await fixture.View(id);
        var item = Assert.Single(row.Items);
        var itemPath = path + "/items/" + item.Id;
        var recorded = await tech.PutAsJsonAsync(itemPath + "/outcome", new { row.Revision, Outcome = outcome, Note = "Ghi nhận tại Farm" });
        await EnsureAsync(recorded);
        await fixture.CheckStockAsync(InventoryDeviceStatus.Issued, released: false);
        await fixture.Act(id, "submit");
        await fixture.Act(id, "revise", admin: true, note: "Bổ sung ghi nhận của kỹ thuật viên.");
        Assert.Equal("RevisionRequested", (await fixture.View(id)).Status);
        await fixture.Act(id, "submit", note: "Báo cáo đã bổ sung.");
        await fixture.Act(id, "approve", admin: true);
        row = await fixture.View(id);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(itemPath + "/receive", new { row.Revision })).StatusCode);
        await fixture.Act(id, "start-return");
        await fixture.Act(id, "finish-return");
        await fixture.CheckStockAsync(InventoryDeviceStatus.Issued, released: false);
        row = await fixture.View(id);
        if (inspection is null)
        {
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(itemPath + "/receive", new { row.Revision })).StatusCode);
        }
        else
        {
            await EnsureAsync(await admin.PostAsJsonAsync(itemPath + "/receive", new { row.Revision }));
            await EnsureAsync(await admin.PostAsJsonAsync(itemPath + "/receive", new { row.Revision }));
            await fixture.CheckStockAsync(InventoryDeviceStatus.Issued, released: false);
            row = await fixture.View(id);
            if (outcome == "Damaged")
                Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(itemPath + "/inspect",
                    new { row.Revision, Condition = "Available" })).StatusCode);
            var request = new { row.Revision, Condition = inspection, Note = "Đã kiểm tra tại HQ" };
            await EnsureAsync(await admin.PostAsJsonAsync(itemPath + "/inspect", request));
            await EnsureAsync(await admin.PostAsJsonAsync(itemPath + "/inspect", request));
        }
        await fixture.Act(id, "complete", true, "Hẹn chuyến kế tiếp nếu còn thiết bị.");
        Assert.Equal(result.ToString(), (await fixture.View(id)).Status);
        await fixture.CheckStockAsync(stockStatus, inspection is not null);
        await fixture.WithDb(async db =>
        {
            Assert.Equal(inspection is null ? 0 : 1, await db.Set<StockMovement>().CountAsync(x => x.Device.Id == f.ZoneAInventoryDeviceId));
            Assert.Equal(2, await db.Set<ElectronicRentalFarmSerial>().CountAsync(x => x.ElectronicRentalId == rental && x.Setup.ReleasedAt == null));
            Assert.Equal(2, await db.Set<RentalInstalledSerial>().CountAsync(x => x.RentalZoneId == db.Set<ElectronicRentalZone>()
                .Where(z => z.ZoneId == f.ZoneAId).Select(z => z.Id).First() || x.RentalZoneId == db.Set<ElectronicRentalZone>()
                .Where(z => z.ZoneId == f.ZoneBId).Select(z => z.Id).First()));
            Assert.True(await db.SensorChannels.AnyAsync(x => x.Id == f.ZoneBChannelId && x.IsActive));
            Assert.Single(await db.SensorReadings.Where(x => x.SourceRecordKey == "b98-history").ToArrayAsync());
        });
        scope = await fixture.WithRepo(repo => repo.PreviewAsync(rental, f.AdminId, default));
        Assert.Equal(inspection is null, scope.Eligible.Any(x => x.SetupId == f.ZoneASetupId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Redeployment_requires_completed_inspection_admin_and_keeps_the_existing_Pi_key(bool includePi)
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        if (includePi) await fixture.ExpireSecondZone();
        using var device = await fixture.DeviceAsync();
        using var admin = await fixture.LoginAsync("admin@example.com");
        using var tech = await fixture.LoginAsync(fixture.TechnicianEmail);
        string? key = null;
        string? serial = null;
        const string espSerial = "B98-ESP";
        await fixture.WithDb(async db =>
        {
            var pi = await db.Gateways.SingleAsync(x => x.Id == f.GatewayId);
            var stock = await db.Set<InstallationDeviceSetup>().Where(x => x.GatewayId == pi.Id)
                .Select(x => x.StockSerial.Device).SingleAsync();
            serial = pi.SerialNumber = stock.DeviceCode;
            var product = await db.Set<InventoryDeviceType>().SingleAsync(x => x.Id == stock.ProductId);
            product.DeploymentRole = GatewayTypes.Uav;
            var board = new Gateway { Code = espSerial, SerialNumber = espSerial, Name = "Zone A", GatewayType = GatewayTypes.Sensor,
                Status = "READY", IsActive = true, CreatedAt = fixture.Clock.Now };
            var model = new InventoryDeviceType { Title = "ESP8266", Active = true, DeploymentRole = GatewayTypes.Sensor };
            db.AddRange(board, model);
            await db.SaveChangesAsync();
            var template = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).SingleAsync(x => x.Id == f.ZoneASetupId);
            var esp = new InstallationDeviceSetup
            {
                StockSerial = new InstallationStockSerial
                {
                    ReportId = template.StockSerial.ReportId, ProposalLineId = template.StockSerial.ProposalLineId,
                    Device = new InventoryDevice { DeviceCode = espSerial, ProductId = model.Id, StockImportId = stock.StockImportId,
                        ImportDate = stock.ImportDate, Status = InventoryDeviceStatus.Issued }
                },
                TripId = template.TripId, ZoneId = f.ZoneAId, GatewayId = board.Id,
                Latitude = 10.89m, Longitude = 106.7m, FunctionalCheck = true, ConfiguredAt = fixture.Clock.Now
            };
            db.Add(esp);
            await db.SaveChangesAsync();
            db.Add(new RentalInstalledSerial { SetupId = esp.Id, RentalZoneId = await db.Set<ElectronicRentalZone>()
                .Where(x => x.ZoneId == f.ZoneAId).Select(x => x.Id).SingleAsync() });
            db.Add(new InstallationGatewayConfiguration
            {
                Registration = new GatewaySensorRegistration { UavGatewayId = pi.Id, SensorGatewayId = board.Id,
                    SensorNodeId = f.ZoneANodeId, RegisteredByUserId = f.AdminId, RegisteredAt = fixture.Clock.Now },
                SensorGatewaySetupId = esp.Id, JobId = f.JobId, Version = 1, SavedByUserId = f.AdminId,
                UavGatewaySetupId = await db.Set<InstallationDeviceSetup>().Where(x => x.GatewayId == pi.Id).Select(x => x.Id).SingleAsync(),
                PayloadJson = "{}", PayloadHash = new string('a', 64), SavedAt = fixture.Clock.Now
            });
            key = await db.GatewayCredentials.Where(x => x.GatewayId == pi.Id).Select(x => x.KeyHash).SingleAsync();
            await db.SaveChangesAsync();
        });
        var id = await fixture.ScheduleAsync(f.ZoneAId, shared: includePi);
        await fixture.ArriveAndStartAsync(id);
        var path = $"/api/rental-retrievals/{id}/items/";
        var items = (await fixture.View(id)).Items;
        if (!includePi) Assert.DoesNotContain(items, x => x.Device.Serial == serial);
        var approvalPath = path + items.Single(x => x.Device.Serial == (includePi ? serial : espSerial)).Id + "/approve-redeployment";
        foreach (var item in items)
            await EnsureAsync(await tech.PutAsJsonAsync(path + item.Id + "/outcome",
                new { Revision = (await fixture.View(id)).Revision, Outcome = "Removed" }));
        await fixture.Act(id, "submit");
        await fixture.Act(id, "approve", admin: true);
        await fixture.Act(id, "start-return");
        await fixture.Act(id, "finish-return");
        foreach (var item in items)
        {
            await EnsureAsync(await admin.PostAsJsonAsync(path + item.Id + "/receive", new { Revision = (await fixture.View(id)).Revision }));
            await EnsureAsync(await admin.PostAsJsonAsync(path + item.Id + "/inspect",
                new { Revision = (await fixture.View(id)).Revision, Condition = "Available" }));
        }
        var stale = new { Revision = (await fixture.View(id)).Revision };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(approvalPath, stale)).StatusCode);
        await fixture.Act(id, "complete", true);
        var approve = new { Revision = (await fixture.View(id)).Revision };
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync(approvalPath, approve)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(approvalPath, stale)).StatusCode);
        await EnsureAsync(await admin.PostAsJsonAsync(approvalPath, approve));
        await EnsureAsync(await admin.PostAsJsonAsync(approvalPath, approve));
        var done = await fixture.View(id);
        Assert.Single(done.History, x => x.Action == "approve-redeployment");
        Assert.NotNull(done.Items.Single(x => x.Device.Serial == (includePi ? serial : espSerial)).RedeploymentApprovedAt);
        var espItem = done.Items.Single(x => x.Device.Serial == espSerial);
        if (includePi)
        {
            Assert.True(espItem.CanApproveRedeployment);
            await EnsureAsync(await admin.PostAsJsonAsync(path + espItem.Id + "/approve-redeployment", new { done.Revision }));
        }
        await fixture.WithDb(async db =>
        {
            var approved = GatewayRedeployment.Candidates(db, fixture.Clock.Now, approved: true);
            if (includePi) Assert.Single(await approved.Where(x => x.Setup.GatewayId == f.GatewayId).ToArrayAsync());
            else
            {
                Assert.False(await approved.AnyAsync(x => x.Setup.GatewayId == f.GatewayId));
                Assert.True(await db.Set<InstallationDeviceSetup>().AnyAsync(x => x.GatewayId == f.GatewayId && x.ReleasedAt == null));
            }
            var old = await approved.Where(x => x.Id == espItem.Id)
                .Select(x => new { x.Setup.GatewayId, x.Setup.TripId, x.Setup.StockSerial }).SingleAsync();
            var board = old.GatewayId!.Value;
            var next = new InstallationDeviceSetup
            {
                StockSerial = new InstallationStockSerial { ReportId = old.StockSerial.ReportId,
                    ProposalLineId = old.StockSerial.ProposalLineId, InventoryDeviceId = old.StockSerial.InventoryDeviceId },
                TripId = old.TripId, ZoneId = f.ZoneBId, GatewayId = board, Latitude = 10m, Longitude = 106m, ConfiguredAt = fixture.Clock.Now
            };
            db.Add(next);
            await db.SaveChangesAsync();
            Assert.False(await approved.AnyAsync(x => x.Id == espItem.Id));
            await Assert.ThrowsAsync<ConflictException>(() => GatewayRedeployment.PreviousEnrollmentAsync(db, next.Id, board, board, default));
            var receiver = new Gateway { Code = "NEW-" + board, Name = "New receiver", GatewayType = GatewayTypes.Uav,
                Status = "READY", IsActive = true, CreatedAt = fixture.Clock.Now };
            db.Add(receiver);
            await db.SaveChangesAsync();
            var source = await GatewayRedeployment.PreviousEnrollmentAsync(db, next.Id, board, receiver.Id, default);
            Assert.NotNull(source);
            Assert.Equal(f.GatewayId, source.GatewayId);
            Assert.Equal(f.ZoneANodeId, source.SensorNodeId);
            var previous = await GatewayRedeployment.PreviousEnrollmentAsync(db, next.Id, board, f.GatewayId, default);
            Assert.NotNull(previous);
            Assert.Equal((f.FarmId, f.ZoneAId, f.ZoneANodeId), (previous.FarmId, previous.ZoneId, previous.SensorNodeId));
            Assert.Equal(key, (await db.GatewayCredentials.SingleAsync(x => x.GatewayId == f.GatewayId && x.IsActive)).KeyHash);
            Assert.Single(await db.SensorReadings.Where(x => x.SourceRecordKey == "b98-history").ToArrayAsync());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mf012_overnight_only_affects_occupied_days_and_can_replan_twice(bool returned)
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        await fixture.ExpireSecondZone();
        var first = await fixture.ScheduleAsync(f.ZoneAId);
        var second = await fixture.ScheduleAsync(f.ZoneBId, 26);
        await fixture.Depart(first);
        var initial = await fixture.View(second);
        Task Notify() => fixture.WithDb(db => new Mf01ScheduleRepository(db, fixture.Clock).NotifyAsync(default));
        await Notify();
        await fixture.WithDb(async db => Assert.Empty(await db.Set<Mf01ScheduleEvent>().Where(e => e.Action == "AFFECTED").ToArrayAsync()));
        int? tripId = null;
        await fixture.WithDb(async db => tripId = (await db.Set<RentalZoneRetrieval>().SingleAsync(x => x.Id == second)).ActiveTripId);
        long token = 0;
        for (var i = 0; i < (returned ? 1 : 2); i++)
        {
            var row = await fixture.View(second);
            fixture.Clock.Now = row.Plan.AppointmentAt.AddHours(-7).AddMinutes(1);
            await Task.WhenAll(Notify(), Notify());
            await Notify();
            await fixture.WithDb(async db =>
            {
                Assert.Equal(i + 1, await db.Set<Mf01ScheduleEvent>().CountAsync(e => e.Action == "AFFECTED" &&
                    e.ResourceId == second && e.Kind == "retrieval"));
                foreach (var actor in new[] { f.AdminId, initial.TechnicianId })
                    Assert.Equal(i + 1, await db.Notifications.CountAsync(n => n.UserId == actor &&
                        n.Channel == NotificationChannel.WEB && n.Subject == "Lịch công tác bị ảnh hưởng"));
            });
            if (returned)
            {
                await fixture.Act(first, "abort", note: "Khách yêu cầu dừng chuyến.");
                await fixture.Act(first, "finish-return");
            }
            await Assert.ThrowsAsync<ConflictException>(() => fixture.Depart(second));
            var change = new Mf01ScheduleChange(row.Revision, token, "AGREED", row.Plan.AppointmentAt.AddDays(1));
            await fixture.WithRepo(repo => repo.ChangeTimeAsync(second, row.TechnicianId, change, false, default));
            await fixture.WithDb(async db => token = await db.Set<Mf01ScheduleEvent>()
                .Where(e => e.ResourceId == second && e.Kind == "retrieval" && e.Action == "AGREED").MaxAsync(e => e.Id));
            await fixture.WithDb(async db => Assert.Equal(tripId,
                (await db.Set<RentalZoneRetrieval>().SingleAsync(x => x.Id == second)).ActiveTripId));
            Assert.Equal(returned, (await fixture.View(first)).ReturnedAt.HasValue);
        }
    }

    [Fact]
    public async Task Mf012_reassign_overnight_only_moves_next_trip_using_candidate_plan()
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        await fixture.ExpireSecondZone();
        var first = await fixture.ScheduleAsync(f.ZoneAId);
        var second = await fixture.ScheduleAsync(f.ZoneBId, 26);
        await fixture.Depart(first);
        var old = await fixture.View(second);
        fixture.Clock.Now = old.Plan.EarliestDepartureAt.AddMinutes(4);
        var next = new User { Email = "replacement@example.test", FullName = "KTV B", CreatedAt = fixture.Clock.Now };
        await fixture.WithDb(async db =>
        {
            next.UserRoles.Add(new UserRole { RoleId = (await db.Roles.SingleAsync(r => r.Name == RoleNames.Technician)).Id });
            db.Add(next);
            await db.SaveChangesAsync();
        });
        Task Replace(int? minutes) => fixture.WithRepo(async repo =>
        {
            await repo.ReassignAsync(second, f.AdminId, new(old.Revision, next.Id, "KTV B sẵn sàng", minutes), default);
            return true;
        });
        await Assert.ThrowsAsync<ConflictException>(() => Replace(null));
        await Assert.ThrowsAsync<ConflictException>(() => Replace(11));
        await Replace(5);
        Assert.Equal(old.TechnicianId, (await fixture.View(first)).TechnicianId);
        Assert.Null((await fixture.View(first)).ReturnedAt);
        var changed = await fixture.View(second);
        Assert.Equal(next.Id, changed.TechnicianId);
        Assert.Equal(old.Plan.AppointmentAt, changed.Plan.AppointmentAt);
        Assert.Equal(old.Plan.LatestDepartureAt.AddMinutes(-5), changed.Plan.EarliestDepartureAt);
        Assert.Equal(old.Items.Select(i => i.Id), changed.Items.Select(i => i.Id));
        await fixture.CheckStockAsync(InventoryDeviceStatus.Issued, false);
    }

    [Fact]
    public async Task Mf012_board_scopes_counts_and_refresh_for_late_and_expired_retrieval()
    {
        await using var fixture = await Scenario.CreateAsync();
        var id = await fixture.ScheduleAsync(fixture.Farm.ZoneAId);
        var row = await fixture.View(id);
        using var admin = await fixture.LoginAsync("admin@example.com");
        using var tech = await fixture.LoginAsync(fixture.TechnicianEmail);
        using var owner = await fixture.LoginAsync("owner@example.com");
        var path = $"/api/mf01/schedules/retrieval/{id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(path)).StatusCode);
        foreach (var expired in new[] { false, true })
        {
            var now = fixture.Clock.Now = expired ? row.Plan.AppointmentAt : row.Plan.LatestDepartureAt.AddMinutes(15);
            var code = expired ? "OVERDUE" : "AT_RISK";
            foreach (var client in new[] { tech, admin })
            {
                var employee = client == tech;
                var list = await ReadAsync(await client.GetAsync($"/api/mf01/schedules?kind=retrieval&id={id}&condition={code}&needsAction=true"));
                Assert.Equal(employee ? 1 : 0, list.GetProperty("total").GetInt32());
                Assert.Equal(employee ? 1 : 0, list.GetProperty("needsActionCount").GetInt32());
                Assert.Equal(1, list.GetProperty("counts").GetProperty(code).GetInt32());
                var detail = await ReadAsync(await client.GetAsync(path));
                Assert.Equal(code, detail.GetProperty("scheduleCondition").GetString());
                Assert.Equal(employee && !expired, detail.GetProperty("canDepart").GetBoolean());
                Assert.Equal(employee, detail.GetProperty("canReschedule").GetBoolean());
                Assert.Equal(expired ? 0 : 15, detail.GetProperty(expired ? "overdueMinutes" : "lateMinutes").GetInt32());
                Assert.Equal(now.AddMinutes(1), detail.GetProperty("nextRefreshAt").GetDateTimeOffset());
                var work = await ReadAsync(await client.GetAsync($"/api/rental-retrievals/{id}"));
                Assert.Equal(code, work.GetProperty("schedule").GetProperty("scheduleCondition").GetString());
                var dashboard = await ReadAsync(await client.GetAsync("/api/rental-retrievals"));
                Assert.Equal(code, dashboard.GetProperty("trips")[0].GetProperty("schedule").GetProperty("scheduleCondition").GetString());
            }
            await fixture.WithDb(db => new Mf01ScheduleRepository(db, fixture.Clock).NotifyAsync(default));
        }
        await fixture.WithDb(async db => Assert.False(await db.Notifications.AnyAsync(n => n.UserId == fixture.Farm.AdminId &&
            (n.Subject == "Trễ giờ xuất phát" || n.Subject == "Đã quá giờ hẹn"))));
    }

    [Fact]
    public async Task Mf012_same_day_preparation_keeps_original_duration_and_history()
    {
        await using var fixture = await Scenario.CreateAsync();
        var id = await fixture.ScheduleAsync(fixture.Farm.ZoneAId);
        var old = await fixture.View(id);
        var now = fixture.Clock.Now = old.Plan.AppointmentAt.AddMinutes(15);
        var change = new Mf01ScheduleChange(old.Revision, 0, "AGREED", now.AddSeconds(old.Plan.OutboundSeconds).AddMinutes(10));
        Task<Mf01SchedulePlan?> Apply(int? minutes) => fixture.WithRepo(r => r.ChangeTimeAsync(id, old.TechnicianId,
            change with { RemainingPreparationMinutes = minutes }, false, default));
        await Assert.ThrowsAsync<ConflictException>(() => Apply(null));
        await Assert.ThrowsAsync<ConflictException>(() => Apply(16));
        var plan = await Apply(0);
        Assert.Equal(now.AddMinutes(10), plan!.WorkStartAt);
        Assert.Equal(old.Plan.PreparationMinutes, (await fixture.View(id)).Plan.PreparationMinutes);
        await fixture.WithDb(async db => Assert.Contains("0 phút", (await db.Set<Mf01ScheduleEvent>()
            .SingleAsync(x => x.Kind == "retrieval" && x.ResourceId == id)).Note));
        await fixture.Depart(id);
    }

    [Fact]
    public async Task Mf01_retrieval_decline_and_admin_transfer_preserve_the_trip()
    {
        await using var fixture = await Scenario.CreateAsync();
        var id = await fixture.ScheduleAsync(fixture.Farm.ZoneAId);
        var old = await fixture.View(id);
        var next = new User { Email = "mf01-next@example.test", FullName = "KTV nhận thu hồi", CreatedAt = fixture.Clock.Now };
        int? trip = null;
        await fixture.WithDb(async db =>
        {
            trip = (await db.Set<RentalZoneRetrieval>().SingleAsync(r => r.Id == id)).ActiveTripId;
            next.UserRoles.Add(new UserRole { RoleId = (await db.Roles.SingleAsync(r => r.Name == RoleNames.Technician)).Id });
            db.Add(next);
            await db.SaveChangesAsync();
        });
        Assert.Null(await fixture.WithRepo(repo => repo.ChangeTimeAsync(id, old.TechnicianId,
            new(old.Revision, 0, "DECLINED", Note: "Giữ lịch cũ"), false, default)));
        var afterContact = await fixture.View(id);
        Assert.Equal(old.Plan, afterContact.Plan);
        var replacement = new RentalRetrievalRepository.Replacement(afterContact.Revision, next.Id, "Điều phối người khác");
        async Task Reassign(int actor) => await fixture.WithRepo(async repo =>
        {
            await repo.ReassignAsync(id, actor, replacement, default);
            return true;
        });
        await Assert.ThrowsAsync<AccessDeniedException>(() => Reassign(old.TechnicianId));
        await Reassign(fixture.Farm.AdminId);
        await Assert.ThrowsAsync<ConflictException>(() => Reassign(fixture.Farm.AdminId));
        await Assert.ThrowsAsync<AccessDeniedException>(() => fixture.WithRepo(repo => repo.GetAsync(id, old.TechnicianId, default)));
        var current = await fixture.WithRepo(repo => repo.GetAsync(id, next.Id, default));
        Assert.Equal(old.Plan, current.Plan);
        Assert.Equal(old.Items.Select(i => i.Id), current.Items.Select(i => i.Id));
        await fixture.WithDb(async db => Assert.Equal(trip,
            (await db.Set<RentalZoneRetrieval>().SingleAsync(r => r.Id == id)).ActiveTripId));
    }

    [Fact]
    public async Task Mf01_retrieval_blocks_service_day_preserves_scope_and_old_revision()
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        var id = await fixture.ScheduleAsync(f.ZoneAId);
        var old = await fixture.View(id);
        var at = old.Plan.AppointmentAt.AddDays(2);
        var service = new ServiceJob { TechnicianId = old.TechnicianId, Type = ServiceJobType.REPAIR,
            Status = ServiceJobStatus.ASSIGNED, ScheduledAt = at.AddHours(5), ScheduledEndAt = at.AddHours(6),
            CreatedAt = fixture.Clock.Now, Incident = new DeviceIncident { FarmId = f.FarmId, ReporterId = old.TechnicianId,
                DeviceCode = "test", Description = "MF03", ReportedAt = fixture.Clock.Now } };
        await fixture.WithDb(async db => { db.Add(service); await db.SaveChangesAsync(); });
        fixture.Clock.Now = old.Plan.LatestDepartureAt.AddSeconds(1);
        using var client = await fixture.LoginAsync(fixture.TechnicianEmail);
        var board = await ReadAsync(await client.GetAsync("/api/mf01/schedules?condition=AT_RISK"));
        Assert.Equal(1, board.GetProperty("total").GetInt32());
        Assert.True(board.GetProperty("items")[0].GetProperty("canDepart").GetBoolean());
        async Task Notify() => await fixture.WithDb(db => new Mf01ScheduleRepository(db, fixture.Clock).NotifyAsync(default));
        await Task.WhenAll(Notify(), Notify());
        await Notify();
        fixture.Clock.Now = old.Plan.AppointmentAt;
        await Notify();
        await Notify();
        await fixture.WithDb(async db => Assert.Equal(new[] { "AT_RISK", "OVERDUE" },
            await db.Set<Mf01ScheduleEvent>().Where(e => e.Kind == "retrieval").OrderBy(e => e.Id).Select(e => e.Action).ToArrayAsync()));
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Act(id, "depart"));
        var input = new Mf01ScheduleChange(old.Revision, 0, "AGREED", at);
        Task<Mf01SchedulePlan?> Move(Mf01ScheduleChange change, bool preview = false) =>
            fixture.WithRepo(repo => repo.ChangeTimeAsync(id, old.TechnicianId, change, preview, default));
        await Assert.ThrowsAsync<ConflictException>(() => Move(input));
        var valid = input with { AppointmentAt = at.AddDays(1) };
        var preview = await Move(valid, true);
        Assert.Equal(old.Revision, (await fixture.View(id)).Revision);
        Assert.Equal(preview, await Move(valid));
        await Assert.ThrowsAsync<ConflictException>(() => Move(valid));
        var updated = await fixture.View(id);
        Assert.Equal(old.Items.Select(i => i.Id), updated.Items.Select(i => i.Id));
        await fixture.WithDb(async db => Assert.Equal(ServiceJobStatus.ASSIGNED,
            (await db.Set<ServiceJob>().SingleAsync(x => x.Id == service.Id)).Status));
        await fixture.Depart(id);
        Assert.NotNull((await fixture.View(id)).DepartedAt);
    }

    [Fact]
    public async Task Whole_Farm_becomes_eligible_and_one_field_assignment_per_day_is_enforced()
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        await fixture.ExpireSecondZone();
        var scope = await fixture.WithRepo(repo => repo.PreviewAsync(f.ElectronicRentalId, f.AdminId, default));
        Assert.Empty(scope.Protected);
        Assert.Equal(2, scope.Eligible.Count(x => x.ZoneId is null));
        var id = await fixture.ScheduleAsync(f.ZoneAId);
        await Assert.ThrowsAsync<ConflictException>(() => fixture.ScheduleAsync(f.ZoneBId, hours: 5));
        await fixture.Depart(id);
        await Assert.ThrowsAsync<ConflictException>(() => fixture.ScheduleAsync(f.ZoneBId, hours: 27));
        await fixture.Act(id, "abort", note: "Khách yêu cầu dừng chuyến.");
        await fixture.Act(id, "finish-return");
        var second = await fixture.ScheduleAsync(f.ZoneBId, hours: 27, shared: true);
        Assert.Equal(3, (await fixture.View(second)).Items.Length);
    }

    [Fact]
    public async Task Cancelled_electronic_rental_uses_issued_snapshot_and_concurrent_schedules_cannot_duplicate_serial()
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        await fixture.WithDb(async db =>
        {
            var rental = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == f.ElectronicRentalId);
            rental.ActivatedAt = null;
            rental.CancellationJson = JsonSerializer.Serialize(new ElectronicRentalRepository.RentalCancellation(rental.Id,
                f.FarmId, 1, new string('a', 64), "DECLINED", "Hết hạn thanh toán", f.AdminId, fixture.Clock.Now,
                1000, 0, true, false, [new(f.ZoneASetupId, f.ZoneASerialId, f.ZoneAId, "ZONE", "snapshot")]),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await db.SaveChangesAsync();
        });
        var scope = await fixture.WithRepo(repo => repo.PreviewAsync(f.ElectronicRentalId, f.AdminId, default));
        Assert.True(scope.Cancelled);
        Assert.Equal(f.ZoneASetupId, Assert.Single(scope.Eligible).SetupId);
        var attempts = await Task.WhenAll(Attempt(), Attempt());
        Assert.Single(attempts, x => x.HasValue);
        Assert.Single(attempts, x => x is null);
        await fixture.WithDb(async db => Assert.Single(await db.Set<RentalRetrievalItem>().Where(x => x.Open).ToArrayAsync()));

        async Task<int?> Attempt()
        {
            try { return await fixture.ScheduleAsync(f.ZoneAId); }
            catch (ConflictException) { return null; }
        }
    }

    [Fact]
    public async Task Renewed_or_unresolved_Zone_cannot_start_scheduled_removal()
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        var id = await fixture.ScheduleAsync(f.ZoneAId);
        await fixture.Depart(id);
        await fixture.Act(id, "arrive", images: [new("image/jpeg", "/9j/2Q==")]);
        fixture.Clock.Now = (await fixture.View(id)).Plan.AppointmentAt;
        await fixture.WithDb(async db =>
        {
            var term = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ZoneId == f.ZoneAId);
            db.Add(new RentalRenewal { ElectronicRentalId = f.ElectronicRentalId, RentalZoneId = term.Id, OwnerId = f.OwnerId,
                CreatedById = f.AdminId, CreatedAt = fixture.Clock.Now, OldEndsAt = term.EndsAt,
                Status = RentalRenewalStatus.PaymentReconciliation, Assisted = true, Days = 5, AmountVnd = 99_000, QuoteJson = "{}" });
            await db.SaveChangesAsync();
        });
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Act(id, "start"));
        await fixture.WithDb(async db =>
        {
            var renewal = await db.Set<RentalRenewal>().SingleAsync();
            renewal.Status = RentalRenewalStatus.Completed;
            renewal.EffectiveFrom = fixture.Clock.Now;
            renewal.EffectiveUntil = fixture.Clock.Now.AddDays(5);
            renewal.ClosedAt = fixture.Clock.Now;
            renewal.AppendixPdf = [1];
            renewal.AppendixHash = new string('a', 64);
            var term = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ZoneId == f.ZoneAId);
            term.EndsAt = fixture.Clock.Now.AddDays(5);
            await db.SaveChangesAsync();
        });
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Act(id, "start"));
        await fixture.Act(id, "abort", note: "Zone đã gia hạn.");
        await fixture.Act(id, "finish-return");
        await Assert.ThrowsAsync<ConflictException>(() => fixture.ScheduleAsync(f.ZoneAId, hours: 27));
    }

    [Fact]
    public async Task Technical_flight_uses_active_Zone_and_failed_or_missing_device_evidence_blocks_approval()
    {
        await using var fixture = await Scenario.CreateAsync();
        var f = fixture.Farm;
        await fixture.WithDb(async db =>
        {
            var gateway = new Gateway { Code = "B98-CLUSTER", Name = "Gateway Zone B", GatewayType = GatewayTypes.Sensor,
                Status = "READY", IsActive = true, CreatedAt = fixture.Clock.Now };
            var shared = await db.Gateways.SingleAsync(x => x.Id == f.GatewayId);
            shared.UavId = f.UavId;
            db.Add(gateway);
            await db.SaveChangesAsync();
            var template = await db.Set<InstallationStockSerial>().Include(x => x.Device).SingleAsync(x => x.Id == f.ZoneASerialId);
            var serial = new InstallationStockSerial
            {
                ReportId = template.ReportId, ProposalLineId = template.ProposalLineId,
                Device = new InventoryDevice { DeviceCode = gateway.Code, ProductId = template.Device.ProductId,
                    StockImportId = template.Device.StockImportId, ImportDate = template.Device.ImportDate, Status = InventoryDeviceStatus.Issued }
            };
            db.Add(serial);
            await db.SaveChangesAsync();
            var original = await db.Set<InstallationDeviceSetup>().SingleAsync(x => x.Id == f.ZoneASetupId);
            var setup = new InstallationDeviceSetup { StockSerialId = serial.Id, TripId = original.TripId, ZoneId = f.ZoneBId,
                Latitude = 10.89m, Longitude = 106.7m, GatewayId = gateway.Id, FunctionalCheck = true, ConfiguredAt = fixture.Clock.Now };
            db.Add(setup);
            await db.SaveChangesAsync();
            var term = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ZoneId == f.ZoneBId);
            db.Add(new RentalInstalledSerial { SetupId = setup.Id, RentalZoneId = term.Id });
            db.Add(new GatewaySensorRegistration { UavGatewayId = f.GatewayId, SensorGatewayId = gateway.Id,
                SensorNodeId = f.ZoneBNodeId, RegisteredByUserId = f.AdminId, RegisteredAt = fixture.Clock.Now });
            await db.SaveChangesAsync();
        });
        var id = await fixture.ScheduleAsync(f.ZoneAId);
        await fixture.ArriveAndStartAsync(id);
        var row = await fixture.View(id);
        var item = Assert.Single(row.Items);
        using var tech = await fixture.LoginAsync(fixture.TechnicianEmail);
        using var device = await fixture.DeviceAsync();
        var path = "/api/rental-retrievals/" + id;
        await EnsureAsync(await tech.PutAsJsonAsync(path + "/items/" + item.Id + "/outcome",
            new { row.Revision, Outcome = "Removed" }));
        Assert.Equal(f.ZoneBId, Assert.Single((await fixture.View(id)).RequiredFlights).ZoneId);
        var plan = new MissionRequest("Kiểm tra Zone B", f.FarmId, f.UavId, f.GatewayId, fixture.Clock.Now.AddMinutes(10),
            fixture.Clock.Now.AddMinutes(20), null, [new(1, null, null, 0, 0, 1, "COLLECT", 0)], null,
            [new(f.ZoneBNodeId, 1, 1)], ZoneId: f.ZoneBId);
        var wrongZone = await tech.PostAsJsonAsync(path + "/flights", plan with { ZoneId = f.ZoneAId });
        Assert.Equal(HttpStatusCode.Conflict, wrongZone.StatusCode);
        var first = (await ReadAsync(await tech.PostAsJsonAsync(path + "/flights", plan))).GetInt32();
        var overlap = await tech.PostAsJsonAsync(path + "/flights", plan);
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        var missionApi = $"/api/device/gateways/{f.GatewayId}/missions";
        await Launch(first, plan.ScheduledStartAt!.Value);
        await EnsureAsync(await device.PostAsJsonAsync(missionApi + "/" + first + "/fail", new { FailureReason = "Mất liên lạc trong fixture" }));
        await fixture.Act(id, "submit");
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Act(id, "approve", admin: true));
        await fixture.Act(id, "start-return");
        await fixture.Act(id, "finish-return");
        await fixture.Act(id, "revise", admin: true, note: "Bay lại sau khi xử lý lỗi.");
        await fixture.Revisit(id);
        var prior = await fixture.View(id);
        await fixture.WithRepo(repo => repo.ChangeTimeAsync(id, prior.TechnicianId,
            new(prior.Revision, 0, "AGREED", prior.Plan.AppointmentAt.AddMinutes(30)), false, default));
        var revised = await fixture.View(id);
        Assert.Equal(prior.Items.Select(x => x.Outcome), revised.Items.Select(x => x.Outcome));
        Assert.Equal(prior.Flights, revised.Flights);
        Assert.Equal(prior.PreviousVisits, revised.PreviousVisits);
        await fixture.ArriveAndStartAsync(id);
        Assert.Single((await fixture.View(id)).PreviousVisits);
        plan = plan with { ScheduledStartAt = fixture.Clock.Now.AddMinutes(10), ScheduledEndAt = fixture.Clock.Now.AddMinutes(20) };
        var second = (await ReadAsync(await tech.PostAsJsonAsync(path + "/flights", plan))).GetInt32();
        await Launch(second, plan.ScheduledStartAt!.Value);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await device.PostAsJsonAsync(missionApi + "/" + second + "/complete", new { })).StatusCode);
        fixture.Clock.Now = fixture.Clock.Now.AddMinutes(2);
        var sensorCode = await fixture.QuerySensorCodeAsync();
        var synced = await ReadAsync(await device.PostAsJsonAsync($"/api/device/gateways/{f.GatewayId}/sync", new
        {
            BatchKey = "b98-verified-device-fixture",
            MissionId = second,
            Records = new[] { new { SensorNodeCode = sensorCode, ChannelCode = "B", SourceRecordKey = "b98-verified-device-fixture",
                Value = 26, MeasuredAt = fixture.Clock.Now.AddSeconds(-60), CollectedAt = fixture.Clock.Now.AddSeconds(-59) } },
            CollectionResults = new[] { new { SensorNodeId = f.ZoneBNodeId, Status = "SUCCESS", AttemptNo = 1, RecordsReceived = 1 } }
        }));
        Assert.Equal(1, synced.GetProperty("accepted").GetInt32());
        await EnsureAsync(await device.PostAsJsonAsync(missionApi + "/" + second + "/complete", new { }));
        await fixture.Act(id, "submit");
        await fixture.WithDb(async db =>
        {
            Assert.Single(await db.SensorReadings.Where(x => x.MissionId == second && x.HistoricalZoneId == f.ZoneBId).ToArrayAsync());
            Assert.Equal(2, await db.Missions.CountAsync(x => x.RentalRetrievalId == id && x.Purpose == "RENTAL_RETRIEVAL_CHECK"));
            Assert.Empty(await db.Set<UavServiceRequest>().ToArrayAsync());
            Assert.All(await db.Set<PayOsTransaction>().ToArrayAsync(), x => Assert.Equal("RENTAL_DEPOSIT", x.PaymentType));
        });
        await fixture.Act(id, "approve", admin: true);
        var approved = await fixture.View(id);
        Assert.Equal("Approved", approved.Status);
        var flight = Assert.Single(approved.Flights, x => x.Id == second);
        Assert.Equal(1, flight.CollectedTargets);
        Assert.Equal(1, flight.ValidReadings);

        async Task Launch(int missionId, DateTimeOffset start)
        {
            var planResponse = await ReadAsync(await device.GetAsync(missionApi + "/next"));
            Assert.Equal(missionId, planResponse.GetProperty("id").GetInt32());
            var revision = planResponse.GetProperty("planRevision").GetInt32();
            var deviceFlight = missionApi + "/" + missionId;
            await EnsureAsync(await device.PostAsJsonAsync(deviceFlight + "/downloaded", new { }));
            fixture.Clock.Now = start;
            Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync(deviceFlight + "/start", new { })).StatusCode);
            var session = new string('a', 32);
            await EnsureAsync(await device.PostAsJsonAsync(deviceFlight + "/launch/ready", new { Session = session, PlanRevision = revision }));
            await EnsureAsync(await tech.PostAsJsonAsync(path + "/flights/" + missionId + "/launch",
                new { ConfirmAircraftReady = true, ConfirmAreaClear = true, PlanRevision = revision, Session = session }));
            await EnsureAsync(await device.PostAsJsonAsync(deviceFlight + "/launch/consume", new { Session = session, PlanRevision = revision }));
        }
    }

    private static async Task EnsureAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        await EnsureAsync(response);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Scenario(ApiFactory root, Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> app,
        RentalEntitlementTests.Mf01Fixture farm, TestClock clock, int technician, string technicianEmail, string office) : IAsyncDisposable
    {
        public RentalEntitlementTests.Mf01Fixture Farm => farm;
        public TestClock Clock => clock;
        public string TechnicianEmail => technicianEmail;

        public async Task<HttpClient> DeviceAsync()
        {
            await root.SeedDeviceCredentialAsync(farm.GatewayId);
            string? code = null;
            await WithDb(async db => code = await db.Gateways.Where(x => x.Id == farm.GatewayId).Select(x => x.Code).SingleAsync());
            var client = app.CreateClient();
            client.DefaultRequestHeaders.Add("X-Gateway-Code", code!);
            client.DefaultRequestHeaders.Add("X-Api-Key", root.DeviceKey);
            return client;
        }

        public async Task<string> QuerySensorCodeAsync()
        {
            string? code = null;
            await WithDb(async db => code = await db.SensorNodes.Where(x => x.Id == farm.ZoneBNodeId).Select(x => x.DeviceCode).SingleAsync());
            return code!;
        }

        public static async Task<Scenario> CreateAsync(bool migrationOnly = false)
        {
            var root = new ApiFactory();
            await root.InitializeAsync();
            var farm = await new RentalEntitlementTests(root).SeedMf01FarmGraphAsync();
            var local = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7));
            var clock = new TestClock(new DateTimeOffset(local.Date.AddDays(1).AddHours(5), local.Offset).ToUniversalTime());
            var app = migrationOnly ? root : root.WithWebHostBuilder(builder => builder.ConfigureServices(s =>
            {
                s.AddSingleton<TimeProvider>(clock);
                s.AddSingleton<ISiteVisitRoutingClient, PaidInstallationWorkflowTests.AsymmetricRouting>();
            }));
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var role = await db.Roles.SingleAsync(r => r.Name == RoleNames.Technician);
            var actor = new User { Email = "b98-technician@example.test", FullName = "KTV kiểm thử thu hồi", CreatedAt = clock.Now };
            actor.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(actor, "Test-password-123!");
            actor.UserRoles.Add(new UserRole { RoleId = role.Id });
            db.Add(actor);
            var rental = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == farm.ElectronicRentalId);
            rental.ActivatedAt = clock.Now.AddMonths(-1);
            var location = await db.Farms.SingleAsync(x => x.Id == farm.FarmId);
            location.Latitude = 10.89m;
            location.Longitude = 106.70m;
            var shared = await db.Set<ElectronicRentalFarmSerial>().Where(x => x.ElectronicRentalId == rental.Id)
                .Select(x => x.Setup).ToArrayAsync();
            foreach (var setup in shared)
            {
                setup.EquipmentScope = "FARM";
                setup.FarmId = farm.FarmId;
                setup.ZoneId = null;
            }
            var office = new SiteVisitOfficeLocation { Name = "HQ kiểm thử", MapsUrl = "https://maps.example.test/",
                Latitude = 10.80m, Longitude = 106.80m };
            db.Add(office);
            db.Add(new SensorReading { SensorChannelId = farm.ZoneBChannelId, SourceRecordKey = "b98-history", Value = 9,
                MeasuredAt = clock.Now.AddDays(-1), CollectedAt = clock.Now.AddDays(-1), ReceivedAt = clock.Now.AddDays(-1) });
            await db.SaveChangesAsync();
            return new(root, app, farm, clock, actor.Id, actor.Email, "SITE_OFFICE_" + office.Id);
        }

        public async Task<HttpClient> LoginAsync(string email)
        {
            var client = app.CreateClient();
            using var login = root.CreateClient();
            var data = await ReadAsync(await login.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("accessToken").GetString());
            return client;
        }

        public async Task<T> WithRepo<T>(Func<RentalRetrievalRepository, Task<T>> action)
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await action(scope.ServiceProvider.GetRequiredService<RentalRetrievalRepository>());
        }

        public async Task WithRenewal(Func<RentalRenewalRepository, Task<int>> action)
        {
            await using var scope = app.Services.CreateAsyncScope();
            await action(scope.ServiceProvider.GetRequiredService<RentalRenewalRepository>());
        }

        public async Task WithDb(Func<AppDbContext, Task> action)
        {
            await using var scope = app.Services.CreateAsyncScope();
            await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        }

        public Task<int> ScheduleAsync(int zone, int hours = 2, bool shared = false) => WithRepo(repo =>
            repo.ScheduleAsync(farm.ElectronicRentalId, null, farm.AdminId, new(technician, [zone], shared,
                new(office, clock.Now.AddHours(hours), 15, 50)), default));

        public Task<RentalRetrievalRepository.Detail> View(int id) => WithRepo(repo => repo.GetAsync(id, farm.AdminId, default));

        public async Task Revisit(int id)
        {
            var row = await View(id);
            await WithRepo(async repo =>
            {
                await repo.ScheduleFlightRevisitAsync(id, farm.AdminId, new(technician, new(office, clock.Now.AddDays(1), 15, 50), row.Revision), default);
                return true;
            });
        }

        public async Task Act(int id, string action, bool admin = false, string? note = null, EvidenceImageData[]? images = null)
        {
            var view = await View(id);
            await WithRepo(async repo =>
            {
                await repo.TransitionAsync(id, admin ? farm.AdminId : technician, action, new(view.Revision, note, images), default);
                return true;
            });
        }

        public async Task Depart(int id)
        {
            clock.Now = (await View(id)).Plan.EarliestDepartureAt;
            await Act(id, "depart");
        }

        public async Task ArriveAndStartAsync(int id)
        {
            await Depart(id);
            clock.Now = (await View(id)).Plan.AppointmentAt;
            await Act(id, "arrive", images: [new("image/jpeg", "/9j/2Q==")]);
            await Act(id, "start");
        }

        public Task ExpireSecondZone() => WithDb(db => db.Set<ElectronicRentalZone>().Where(x => x.ZoneId == farm.ZoneBId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.EndsAt, clock.Now.AddMinutes(-1))));

        public Task CheckStockAsync(InventoryDeviceStatus expected, bool released) => WithDb(async db =>
        {
            var serial = await db.Set<InstallationStockSerial>().Include(x => x.Device).SingleAsync(x => x.Id == farm.ZoneASerialId);
            Assert.Equal(expected, serial.Device.Status);
            Assert.Equal(released, serial.ReleasedAt.HasValue);
        });

        public async ValueTask DisposeAsync()
        {
            if (!ReferenceEquals(app, root)) await app.DisposeAsync();
            await root.DisposeAsync();
        }
    }
}

using System.Net;
using System.Net.Http.Json;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public partial class DeviceIncidentTests
{
    private const string IntakePath = "/api/device-incidents";
    private const string FirstPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
    private const string SecondPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Concurrent_requests_with_one_key_commit_one_incident_and_one_set_of_notifications(bool differentImage)
    {
        using var owner = await Login("owner@example.com");
        using var secondClient = factory.CreateApiClient();
        secondClient.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "Concurrent incident intake", CreatedAt = DateTimeOffset.UtcNow };
        db.Farms.Add(farm);
        await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        var key = Guid.NewGuid().ToString("N");
        var detected = new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var first = new CreateDeviceIncidentRequest(null, " Signal lost ", FarmId: farm.Id, DetectedAt: detected,
            ReportedImpact: "  ", Images: [new("image/png", FirstPng)], ClientRequestId: key);
        var second = first with
        {
            ClientRequestId = $" {key} ", Description = "Signal lost", ReportedImpact = null,
            DetectedAt = detected.ToOffset(TimeSpan.FromHours(7)),
            Images = [new("image/png", differentImage ? SecondPng : FirstPng.Insert(12, "\n"))]
        };

        // Release both writers only after two independent PostgreSQL sessions are waiting.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var gate = await db.Database.BeginTransactionAsync(deadline.Token);
        await FlightReservation.LockAsync(db, deadline.Token);
        var firstSend = owner.PostAsJsonAsync(IntakePath, first, deadline.Token);
        var secondSend = secondClient.PostAsJsonAsync(IntakePath, second, deadline.Token);
        while (await db.Database.SqlQuery<int>($"""
            SELECT count(DISTINCT pid)::int AS "Value" FROM pg_locks
            WHERE locktype = 'advisory' AND objid = 74611001 AND NOT granted
              AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
            """).SingleAsync(deadline.Token) < 2)
            await Task.Delay(25, deadline.Token);
        await gate.CommitAsync(deadline.Token);
        var responses = await Task.WhenAll(firstSend, secondSend);
        var created = Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Created);
        var other = Assert.Single(responses, x => x != created);
        Assert.Equal(differentImage ? HttpStatusCode.Conflict : HttpStatusCode.OK, other.StatusCode);
        var id = (await Data(created)).GetProperty("id").GetInt32();
        if (!differentImage) Assert.Equal(id, (await Data(other)).GetProperty("id").GetInt32());

        // Recover the committed result without passing the first response's ID.
        var winner = responses[0] == created ? first : second;
        using var replay = await owner.PostAsJsonAsync(IntakePath, winner);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var recovered = await Data(replay);
        Assert.Equal(id, recovered.GetProperty("id").GetInt32());
        var stored = await db.DeviceIncidents.Include(x => x.Images).SingleAsync(x => x.FarmId == farm.Id);
        Assert.Equal(key, stored.ClientRequestId);
        Assert.Matches("^[0-9A-F]{64}$", stored.PayloadHash!);
        Assert.Equal(stored.ReportedAt, recovered.GetProperty("reportedAt").GetDateTimeOffset());
        Assert.Equal(Convert.FromBase64String(winner.Images![0].DataBase64), Assert.Single(stored.Images).Content);

        var adminIds = await db.Users.Where(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == RoleNames.FarmAdministrator))
            .Select(x => x.Id).ToArrayAsync();
        var notifications = await db.Notifications.Where(x => x.Subject == "Đã báo sự cố dữ liệu thiết bị" &&
            x.Message.Contains($"Sự cố #{id} tại nông trại #{farm.Id} cần xác định thiết bị.")).ToArrayAsync();
        Assert.NotEmpty(adminIds);
        Assert.Equal(adminIds.Length * 2, notifications.Length);
        foreach (var admin in adminIds)
            foreach (var channel in new[] { NotificationChannel.WEB, NotificationChannel.EMAIL })
                Assert.Single(notifications, x => x.UserId == admin && x.Channel == channel);
    }

    [Fact]
    public async Task Keys_are_scoped_to_each_reporter_and_unkeyed_requests_still_create_separate_incidents()
    {
        using var owner = await Login("owner@example.com");
        using var admin = await Login("admin@example.com");
        var f = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mission = new Mission { FarmId = f.FarmId, UavId = f.UavId, GatewayId = f.GatewayId,
            Name = "Reporter's mission", CreatedByUserId = f.OwnerId, Status = MissionStatus.FAILED, CreatedAt = DateTimeOffset.UtcNow };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();
        var email = $"retry-peer-{Guid.NewGuid():N}@example.test";
        await Data(await factory.CreateFixtureUserAsync(admin, new { email, fullName = "Second reporter", password = "Test-password-123!", roles = new[] { "FarmOwner" } }));
        await factory.AssignFarmAsync(f.FarmId, email);
        using var peer = await Login(email);
        var request = new CreateDeviceIncidentRequest(null, "Missing readings", FarmId: f.FarmId, ClientRequestId: Guid.NewGuid().ToString("N"));
        var invalid = request with { Images = [new("image/png", "invalid")] };
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(IntakePath, invalid)).StatusCode);
        // Discard the first response body to simulate a client that never received the incident ID.
        using (var submitted = await owner.PostAsJsonAsync(IntakePath, request))
            Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        using var repeat = await owner.PostAsJsonAsync(IntakePath, request with { Images = [] });
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        var id = (await Data(repeat)).GetProperty("id").GetInt32();
        Assert.Equal(id, await db.DeviceIncidents.Where(x => x.ReporterId == f.OwnerId && x.ClientRequestId == request.ClientRequestId)
            .Select(x => x.Id).SingleAsync());
        foreach (var changed in new[]
        {
            request with { FarmId = f.OtherFarmId }, request with { MissionId = mission.Id }, request with { Description = "Different report" },
            request with { ReportedZoneId = f.ZoneBId }, request with { DetectedAt = DateTimeOffset.UtcNow.AddHours(-1) },
            request with { SymptomCode = "OTHER" }, request with { ReportedImpact = "Watering delayed" }
        })
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(IntakePath, changed)).StatusCode);

        using var peerResponse = await peer.PostAsJsonAsync(IntakePath, request);
        Assert.Equal(HttpStatusCode.Created, peerResponse.StatusCode);
        var peerId = (await Data(peerResponse)).GetProperty("id").GetInt32();
        Assert.NotEqual(id, peerId);
        Assert.Equal(peerId, (await Data(await peer.PostAsJsonAsync(IntakePath, request))).GetProperty("id").GetInt32());
        var legacyRequest = new { farmId = f.FarmId, description = request.Description };
        using var legacyFirst = await owner.PostAsJsonAsync(IntakePath, legacyRequest);
        using var legacySecond = await owner.PostAsJsonAsync(IntakePath, legacyRequest);
        Assert.Equal(HttpStatusCode.Created, legacyFirst.StatusCode);
        Assert.Equal(HttpStatusCode.Created, legacySecond.StatusCode);
        Assert.NotEqual((await Data(legacyFirst)).GetProperty("id").GetInt32(), (await Data(legacySecond)).GetProperty("id").GetInt32());
        Assert.Equal(2, await db.DeviceIncidents.CountAsync(x => x.FarmId == f.FarmId && x.ClientRequestId == null && x.PayloadHash == null));
        Assert.Equal(2, await db.DeviceIncidents.CountAsync(x => x.ClientRequestId == request.ClientRequestId));
    }
}

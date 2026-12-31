using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit.Abstractions;

namespace FarmMonitoring.IntegrationTests;

public sealed class InstallationPreviewTests
{
    [Fact]
    public void Prefer_current_real_channels_and_only_fill_gaps_with_marked_samples()
    {
        var since = DateTimeOffset.UtcNow;
        var temp = new FieldReading("air_temperature", "Temp", "°C", "T", 26.5m, since);
        var humidity = new FieldReading("air_humidity", "Humidity", "%", "H", 64m, since);
        var device = new FieldDevice(1, 1, 1, 1, null, "DHT11", "S1", [], null, null, null, true,
            [temp, humidity], null, LatestReadings: [temp with { Value = 0 }, humidity with { Value = 72, MeasuredAt = since.AddMinutes(-1) }]);
        var readings = InstallationFieldRepository.PreviewReadings(device, since);
        Assert.Equal(0m, readings[0].Value);
        Assert.False(readings[0].Simulated);
        Assert.Equal(64m, readings[1].Value);
        Assert.True(readings[1].Simulated);
        Assert.False(humidity.Simulated);
        Assert.All(InstallationFieldRepository.PreviewReadings(device with { LatestReadings = [] }, since),
            reading => Assert.True(reading.Simulated));
    }
}

[Collection("PostgreSQL Auth")]
public sealed class PaidInstallationWorkflowTests(ApiFactory factory, ITestOutputHelper? output = null)
{
    [Fact]
    public async Task Field_trip_overview_keeps_latest_draft_only_for_the_assigned_technician()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        // Shadow only this connection, never seed real jobs. Different upper bounds exercise the job filter.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TEMP TABLE installation_trips ON COMMIT DROP AS SELECT * FROM public.installation_trips WITH NO DATA;
            INSERT INTO pg_temp.installation_trips
                ("Id","JobId","Number","TechnicianId","PlanJson","ArrivalImagesJson","ReportDraftJson","OverrunNotified","SupplementDelayNotified")
            SELECT n, CASE WHEN n=9 THEN 2 ELSE 1 END, n, 1, jsonb_build_object('n',n),
                jsonb_build_array(repeat('a',30000)), jsonb_build_object('n',n,'text',repeat('x',360000)),false,false
            FROM generate_series(1,9) n;
            """);
        var original = db.Set<InstallationTrip>().AsNoTracking().Where(x => x.JobId == 1).OrderBy(x => x.Number);
        var baseline = await original.ToArrayAsync();
        Assert.Equal(8, baseline.Length);
        foreach (var technician in new[] { false, true })
        {
            var query = InstallationFieldRepository.OverviewTrips(db, 1, technician);
            var rows = await query.ToArrayAsync();
            Assert.Equal(baseline.Select(t => (t.Id, t.Number, t.PlanJson)), rows.Select(t => (t.Id, t.Number, t.PlanJson)));
            Assert.All(rows, row => Assert.Null(row.ArrivalImagesJson));
            Assert.All(rows[..^1], row => Assert.Null(row.ReportDraftJson));
            Assert.Equal(technician ? baseline[^1].ReportDraftJson : null, rows[^1].ReportDraftJson);
            Assert.DoesNotContain("ArrivalImagesJson", query.ToQueryString());
            // A constant NULL can still carry the output alias. Only the technician may read the column.
            if (technician) Assert.Contains(".\"ReportDraftJson\"", query.ToQueryString());
            else Assert.DoesNotContain(".\"ReportDraftJson\"", query.ToQueryString());
            if (Environment.GetEnvironmentVariable("SMARTFARM_TRIP_BENCHMARK") != "1") continue;
            // Alternate execution order so both shapes see the same connection and warm cache.
            var samples = new[] { new List<double>(), new List<double>() };
            for (int n = 0; n < 34; n++)
            {
                for (int step = 0; step < 2; step++)
                {
                    var shape = (n + step) % 2;
                    IQueryable<InstallationTrip> selected = shape == 0 ? original : query;
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    await selected.ToArrayAsync();
                    if (n >= 3) samples[shape].Add(timer.Elapsed.TotalMilliseconds);
                }
            }
            for (int shape = 0; shape < 2; shape++)
            {
                var times = samples[shape];
                times.Sort();
                var chars = (shape == 0 ? baseline : rows).Sum(t => t.PlanJson.Length +
                    (t.ArrivalImagesJson?.Length ?? 0) + (t.ReportDraftJson?.Length ?? 0));
                output?.WriteLine($"TRIP_METRIC technician={technician} baseline={shape == 0} chars={chars} p50={times[15]:F3} p95={times[29]:F3} ms");
            }
        }
        await tx.RollbackAsync();
    }

    // Keep server exceptions in the failing test's TRX without logging payment
    // payloads, connection strings or provider tokens.
    private sealed class RequestErrorOutput(ITestOutputHelper output) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new RequestLogger(output, categoryName);
        public void Dispose() { }

        private sealed class RequestLogger(ITestOutputHelper output, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel level) => level >= LogLevel.Error;
            public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(level) || exception is null ||
                    !category.EndsWith("ExceptionHandlingMiddleware", StringComparison.Ordinal)) return;
                var trace = (state as IEnumerable<KeyValuePair<string, object?>>)?
                    .FirstOrDefault(x => x.Key == "TraceId").Value;
                try
                {
                    output.WriteLine($"Unhandled request exception; TraceId={trace}");
                    for (var current = exception; current is not null; current = current.InnerException)
                    {
                        output.WriteLine($"Exception type: {current.GetType().FullName}");
                        if (current is PostgresException pg)
                            output.WriteLine($"SQLSTATE={pg.SqlState}; Constraint={pg.ConstraintName}; Table={pg.TableName}");
                        output.WriteLine(current.StackTrace ?? "No stack trace.");
                    }
                }
                catch (InvalidOperationException)
                {
                    // A background host can finish after xUnit closes this test's output.
                }
            }
        }
    }
    [Fact]

    public async Task B12_Migration_preserves_existing_schema_85_rows()
    {
        await using var disposable = new ApiFactory { InitialMigration = "20261130204957_ElectronicRentalAgreement" };
        await disposable.InitializeAsync();
        await using var scope = disposable.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrationCheckpoint.AssertAppliedAsync(db, 85);
        var before = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        var admin = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        Assert.Equal(1, await MigrationCheckpoint.InsertLegacyRentalTermsAsync(db, "AgriSky fixture", "Phiên bản 1", admin));
        await db.GetService<IMigrator>().MigrateAsync("20261130220235_RentalEquipmentSupplements");
        await MigrationCheckpoint.AssertAppliedAsync(db, 86);
        Assert.Equal(before, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Equal("AgriSky fixture", await db.Set<RentalTermsVersion>().Select(x => x.Company).SingleAsync());
        Assert.Empty(await db.Set<RentalSupplement>().ToArrayAsync());
    }

    [Fact]
    public async Task B941_Video_policy_column_is_added_with_legacy_default_and_removed_on_downgrade()
    {
        const string previous = "20261205001146_B941RentalTenantReview";
        const string policy = "20261205050627_B941RentalVideoPolicyVersion";
        await using var historical = new ApiFactory { InitialMigration = previous };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        Assert.Equal(1, await MigrationCheckpoint.InsertLegacyRentalTermsAsync(db, "Legacy company", "Legacy terms", admin));

        Task<bool> HasPolicyColumnAsync() => db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM information_schema.columns WHERE table_schema = 'public'
                    AND table_name = 'rental_terms_versions' AND column_name = 'VideoPolicyVersion'
            ) AS "Value"
            """).SingleAsync();

        var migrator = db.GetService<IMigrator>();
        Assert.False(await HasPolicyColumnAsync());
        await migrator.MigrateAsync(policy);
        Assert.True(await HasPolicyColumnAsync());
        var terms = await db.Set<RentalTermsVersion>().AsNoTracking()
            .Select(row => new { row.Id, row.Company, row.Terms, row.AuthorId, row.VideoPolicyVersion }).SingleAsync();
        Assert.Equal(0, terms.VideoPolicyVersion);
        Assert.Equal("Legacy company", terms.Company);
        Assert.Equal("Legacy terms", terms.Terms);
        Assert.Equal(admin, terms.AuthorId);

        await migrator.MigrateAsync(previous);
        Assert.False(await HasPolicyColumnAsync());
        Assert.Equal(terms.Id, await db.Set<RentalTermsVersion>().Select(x => x.Id).SingleAsync());
        Assert.Equal("Legacy terms", await db.Set<RentalTermsVersion>().Select(x => x.Terms).SingleAsync());
    }

    [Fact]
    public async Task B942_lifecycle_migration_preserves_existing_terms_without_retroactive_forfeiture()
    {
        const string previous = "20261205050627_B941RentalVideoPolicyVersion";
        const string next = "20261205070336_B942RentalPaymentLifecycle";
        await using var historical = new ApiFactory { InitialMigration = previous };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var author = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        Assert.Equal(1, await MigrationCheckpoint.InsertLegacyRentalTermsAsync(db, "Legacy company", "Legacy terms", author));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(next);
        var terms = await db.Set<RentalTermsVersion>().AsNoTracking()
            .Select(row => new { row.NonPaymentForfeiture, row.Terms }).SingleAsync();
        Assert.False(terms.NonPaymentForfeiture);
        Assert.Equal("Legacy terms", terms.Terms);
        await migrator.MigrateAsync(previous);
        Assert.Equal("Legacy terms", await db.Set<RentalTermsVersion>().Select(row => row.Terms).SingleAsync());
    }

    [Fact]
    public async Task B942_checkout_recovery_migration_adds_and_removes_configuration_failure_markers()
    {
        const string previous = "20261205070336_B942RentalPaymentLifecycle";
        const string next = "20261205075423_B942CheckoutRecovery";
        await using var historical = new ApiFactory { InitialMigration = previous };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Task<int> Columns() => db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM information_schema.columns
            WHERE table_schema = 'public' AND (
                (table_name = 'device_proposals' AND column_name = 'deposit_configuration_failed_at')
                OR (table_name = 'electronic_rentals' AND column_name = 'BalanceConfigurationFailedAt'))
            """).SingleAsync();
        var migrator = db.GetService<IMigrator>();
        Assert.Equal(0, await Columns());
        await migrator.MigrateAsync(next);
        Assert.Equal(2, await Columns());
        await migrator.MigrateAsync(previous);
        Assert.Equal(0, await Columns());
    }

    [Fact]
    public async Task Upgrades_schema_80_on_disposable_postgres()
    {
        await using var before = new ApiFactory { InitialMigration = "20261130092312_RentalAdjustments", SeedAccounts = false };
        await before.InitializeAsync();
        await using var scope = before.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrationCheckpoint.AssertAppliedAsync(db, 80);
        await db.GetService<IMigrator>().MigrateAsync("20261130160345_InstallationDossierAcceptance");
        await MigrationCheckpoint.AssertAppliedAsync(db, 81);
        Assert.Empty(await db.Set<InstallationRequest>().Select(x => x.SurveyZoneLinksJson).ToArrayAsync());
        Assert.Empty(await db.InstallationJobs.Select(x => x.AcceptanceDeadlineAt).ToArrayAsync());
        Assert.Empty(await db.InstallationJobs.Select(x => new { x.TripStartAt, x.TripEndAt, x.TripPlanJson }).ToArrayAsync());
    }

    [Fact]
    public async Task B09_upgrades_schema_82_on_disposable_postgres()
    {
        await using var before = new ApiFactory { InitialMigration = "20261130175124_InstallationStockPreparation" };
        await before.InitializeAsync();
        await using var scope = before.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrationCheckpoint.AssertAppliedAsync(db, 82);
        var users = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.NotEmpty(users);
        await db.GetService<IMigrator>().MigrateAsync("20261130195422_InstallationFieldWork");
        await MigrationCheckpoint.AssertAppliedAsync(db, 83);
        Assert.Equal(users, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Empty(await db.Set<InstallationTrip>().Select(x => x.Id).ToArrayAsync());
    }

    [Fact]
    public Task Mf01_expired_supplement_reuses_current_trip() => RunFieldWorkflowAsync(false, edge: "reschedule-trip");

    [Fact]
    public Task B09_scopes_field_work_keeps_calendar_locked_and_reserves_replacement() => RunFieldWorkflowAsync(false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task B11_owner_signs_before_installation_and_activates_after_acceptance(bool prepaid) => RunFieldWorkflowAsync(true, prepaid, legacyCropFlex: false);

    [Fact]
    public async Task B10_upgrades_schema_83_on_disposable_postgres()
    {
        await using var before = new ApiFactory { InitialMigration = "20261130195422_InstallationFieldWork" };
        await before.InitializeAsync();
        await using var scope = before.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrationCheckpoint.AssertAppliedAsync(db, 83);
        var users = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.NotEmpty(users);
        await db.GetService<IMigrator>().MigrateAsync("20261130201905_InstallationCustomerAcceptance");
        await MigrationCheckpoint.AssertAppliedAsync(db, 84);
        Assert.Equal(users, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Empty(await db.Set<InstallationAcceptance>().ToArrayAsync());
    }

    [Fact]
    public async Task B11_Upgrades_schema_and_backfills_verified_deposit_without_changing_sources()
    {
        await using var disposable = new ApiFactory();
        await disposable.InitializeAsync();
        var (proposalId, _, holdId) = await SeedPaidAsync("owner@example.com", source: disposable);
        await using var scope = disposable.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = db.GetService<IMigrator>();
        var paymentId = await db.Set<PayOsTransaction>().Where(x => x.RentalProposalId == proposalId).Select(x => x.Id).SingleAsync();
        await migrator.MigrateAsync("20261130201905_InstallationCustomerAcceptance");
        await MigrationCheckpoint.AssertAppliedAsync(db, 84);
        await migrator.MigrateAsync("20261130204957_ElectronicRentalAgreement");
        await migrator.MigrateAsync("20261130204957_ElectronicRentalAgreement");
        await MigrationCheckpoint.AssertAppliedAsync(db, 85);
        await migrator.MigrateAsync();
        var contract = await db.Set<ElectronicRental>().SingleAsync(x => x.ProposalId == proposalId);
        Assert.Null(contract.TenantProfileJson);
        Assert.Equal(paymentId, contract.DepositTransactionId);
        Assert.Equal(115500, contract.BalanceVnd);
        Assert.Equal(16500, contract.CropFlexVnd);
        Assert.Null(contract.RequestId);
        Assert.Empty(await db.Set<RentalDocument>().ToArrayAsync());
        Assert.Equal("SUCCEEDED", await db.Set<PayOsTransaction>().Where(x => x.Id == paymentId).Select(x => x.Status).SingleAsync());
        Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
    }

    [Fact]
    public async Task B031_Blocked_owner_preserves_deposit_and_reconciliation_recovers_once()
    {
        var (id, _, holdId) = await SeedPaidAsync("admin@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Set<PayOsTransaction>().SingleAsync(x => x.RentalProposalId == id);
        var proposal = await db.DeviceProposals.Include(x => x.Consultation).SingleAsync(x => x.Id == id);
        var hold = await db.Set<RentalStockHold>().SingleAsync(x => x.Id == holdId);
        row.Status = "PENDING";
        row.PaymentLinkId = Guid.NewGuid().ToString();
        row.PaidAt = row.VerifiedAt = proposal.DepositConfirmedAt = hold.ConfirmedAt = null;
        proposal.Status = ProposalStatus.WAITING_DEPOSIT;
        hold.Status = RentalStockHoldStatus.Temporary;
        await db.SaveChangesAsync();
        var repo = scope.ServiceProvider.GetRequiredService<IPayOsRepository>();
        var now = DateTimeOffset.UtcNow;
        var proof = new PayOsProviderStatus("Paid", row.AmountVnd, row.PaymentLinkId, "recovery", now.ToString("O"), row.OrderCode, row.AmountVnd);
        await repo.ApplyReconciliationAsync(row.OrderCode, proof, now, default);
        Assert.Equal("SUCCEEDED", await db.Set<PayOsTransaction>().Where(x => x.Id == row.Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(ProposalStatus.DEPOSIT_CONFIRMED, await db.DeviceProposals.Where(x => x.Id == id).Select(x => x.Status).SingleAsync());
        Assert.False(await db.InstallationRequests.AnyAsync(x => x.ProposalId == id));
        proposal.Consultation.Email = $"recovered-{id}@example.test";
        await db.SaveChangesAsync();
        await repo.ApplyReconciliationAsync(row.OrderCode, proof, now, default);
        await repo.ApplyReconciliationAsync(row.OrderCode, proof, now, default);
        var request = await db.InstallationRequests.SingleAsync(x => x.ProposalId == id);
        Assert.Equal(request.Id, (await db.Set<ElectronicRental>().SingleAsync(x => x.ProposalId == id)).RequestId);
        Assert.Equal(1, await db.Users.CountAsync(x => x.Email == proposal.Consultation.Email));
    }

    [Fact]
    public async Task B031_Verified_deposit_creates_one_linked_dossier_without_activation()
    {
        var (proposalId, _, holdId) = await SeedPaidAsync("owner@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Set<PayOsTransaction>().SingleAsync(x => x.RentalProposalId == proposalId);
        var proposal = await db.DeviceProposals.SingleAsync(x => x.Id == proposalId);
        var hold = await db.Set<RentalStockHold>().Include(x => x.Lines).SingleAsync(x => x.Id == holdId);
        var typeId = hold.Lines.Single().InventoryDeviceTypeId;
        var type = await db.Set<InventoryDeviceType>().SingleAsync(x => x.Id == typeId);
        var listing = new PublicContent { Kind = PublicContentKind.DEVICE, Title = type.Title, Sku = type.Sku,
            InventoryDeviceTypeId = typeId, EstimatedMonthlyRentVnd = 55000, Body = "Sensor", Published = true, AllowRental = true };
        db.Add(listing);
        await db.SaveChangesAsync();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var zone = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!, options)!.Single();
        var device = zone.Devices!.Single();
        proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(new[] { zone with { Devices = [device with {
            Snapshot = device.Snapshot with { PublicContentId = listing.Id, Sku = type.Sku, InventoryDeviceTypeId = typeId }
        }] } }, options);
        row.Status = "PENDING"; row.PaymentLinkId = Guid.NewGuid().ToString(); row.PaidAt = null; row.VerifiedAt = null;
        proposal.Status = ProposalStatus.WAITING_DEPOSIT; proposal.DepositConfirmedAt = null;
        hold.Status = RentalStockHoldStatus.Temporary; hold.ConfirmedAt = null;
        await db.SaveChangesAsync();

        var repo = scope.ServiceProvider.GetRequiredService<IPayOsRepository>();
        var now = DateTimeOffset.UtcNow;
        var callback = new PayOsVerifiedWebhook(true, "00", row.OrderCode, row.AmountVnd, row.PaymentLinkId,
            "b11-verified-deposit", now.ToString("O"));
        Assert.True(await repo.ApplyVerifiedAsync(callback, now, default));
        Assert.True(await repo.ApplyVerifiedAsync(callback, now, default));
        var contract = await db.Set<ElectronicRental>().SingleAsync(x => x.ProposalId == proposalId);
        var installation = await db.InstallationRequests.SingleAsync(x => x.ProposalId == proposalId);
        Assert.Equal(installation.Id, contract.RequestId);
        Assert.Null(installation.SubmittedByUserId);
        Assert.Null(installation.ReviewedByUserId);
        Assert.Equal(InstallationRequestStatus.APPROVED, installation.Status);
        Assert.Equal(1, await db.Zones.CountAsync(z => z.FarmId == installation.FarmId));
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.Channel == NotificationChannel.WEB &&
            n.Subject == "Bổ sung thông tin bên thuê" && n.Message.Contains("HĐ-" + contract.Id + " ")));
        Assert.Null(contract.RentalContractId);
        Assert.Equal(row.Id, contract.DepositTransactionId);
        Assert.Equal(115500, contract.BalanceVnd);
        Assert.Equal(16500, contract.CropFlexVnd);

        // A later catalog change must not reprice an approved proposal, deposit or issued contract.
        using var admin = await LoginAsync("admin@example.com");
        // Compare PostgreSQL jsonb values on both sides, including its canonical key order.
        await db.Entry(proposal).ReloadAsync();
        await db.Entry(row).ReloadAsync();
        await db.Entry(contract).ReloadAsync();
        var original = (proposal.ApprovedRentalZonesJson, row.AmountVnd, contract.SnapshotJson, contract.BalanceVnd);
        (await admin.PutAsJsonAsync($"/api/admin/public-devices/{listing.Id}", new {
            kind = "DEVICE", title = type.Title, inventoryDeviceTypeId = typeId, expectedRevision = listing.Revision,
            body = "Cập nhật giá", estimatedMonthlyRentVnd = 70000
        })).EnsureSuccessStatusCode();
        await db.Entry(listing).ReloadAsync();
        Assert.Equal(70000, listing.EstimatedMonthlyRentVnd);
        await db.Entry(proposal).ReloadAsync();
        await db.Entry(row).ReloadAsync();
        await db.Entry(contract).ReloadAsync();
        Assert.Equal(original, (proposal.ApprovedRentalZonesJson, row.AmountVnd, contract.SnapshotJson, contract.BalanceVnd));
        Assert.Equal(RentalStockHoldStatus.Confirmed, hold.Status);
        Assert.Equal(1, await db.InstallationRequests.CountAsync(x => x.ProposalId == proposalId));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    public Task B12_Uses_existing_zone_and_publishes_only_after_rent_payment(bool zeroService, int repetition)
    {
        _ = repetition;
        return RunFieldWorkflowAsync(true, true, true, zeroService);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public Task B12_Conflicting_customer_decisions_are_serialized(bool zeroService, int repetition)
    {
        _ = repetition;
        return RunFieldWorkflowAsync(true, true, true, zeroService,
            conflictingCustomerDecision: true, stopAfterDecisionRace: true);
    }

    [Theory]
    [InlineData("late-payment")]
    [InlineData("expired-zone")]
    public Task B12_Stops_activation_when_paid_at_the_wrong_time(string edge) =>
        RunFieldWorkflowAsync(true, true, true, false, edge);

    [Theory]
    [InlineData("decline-no-order")]
    [InlineData("decline-open")]
    [InlineData("decline-paid")]
    [InlineData("decline-unknown")]
    public Task B911_owner_declines_only_releasing_stock_after_verified_nonpayment(string edge) =>
        RunFieldWorkflowAsync(true, prepaid: true, supplement: true, edge: edge);

    internal sealed class TestClock : TimeProvider
    {
        public DateTimeOffset? FixedUtcNow { get; set; }
        public override DateTimeOffset GetUtcNow() => FixedUtcNow ?? DateTimeOffset.UtcNow;
    }

    private static DateTimeOffset NextFieldAppointment(DateTimeOffset after)
    {
        var vietnam = TimeSpan.FromHours(7);
        // 10:00 leaves room for the fixture's 20-minute outbound and 25-minute return routes.
        return new DateTimeOffset(after.ToOffset(vietnam).Date.AddDays(1).AddHours(10), vietnam).ToUniversalTime();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task B13_uses_active_farm_through_scoped_installation_and_payment(bool late) =>
        RunFieldWorkflowAsync(true, prepaid: true, expansion: true, edge: late ? "zone-late" : null);

    [Fact]
    public Task B133_saves_verification_and_only_publishes_the_approved_snapshot() =>
        RunFieldWorkflowAsync(true, prepaid: true, expansion: true, edge: "zone-verification");

    [Fact]
    public Task B911_does_not_publish_a_changed_rental_boundary_after_serial_issue() =>
        RunFieldWorkflowAsync(true, prepaid: true, expansion: true, edge: "zone-boundary");

    [Fact]
    public Task B133_equipment_supplement_does_not_create_a_new_survey_checklist() =>
        RunFieldWorkflowAsync(true, prepaid: true, supplement: true);

    [Fact]
    public Task Supplement_checkouts_reserve_unique_orders_before_provider_calls_and_reuse_pending_links() =>
        RunFieldWorkflowAsync(true, prepaid: true, supplement: true, forceSupplementOrderCollision: true);

    [Fact]
    public Task B2_2_2_assigned_technician_records_gateway_registration_during_field_configuration() =>
        RunFieldWorkflowAsync(true, prepaid: true, registerGatewayDuringConfiguration: true);

    [Fact]
    public Task B2_2_2_zone_expansion_reuses_active_farm_gateway_for_new_zone_registration() =>
        RunFieldWorkflowAsync(true, prepaid: true, expansion: true, registerGatewayDuringExpansion: true);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task B2_2_2_rental_supplement_reuses_farm_gateway_without_affecting_existing_registration(int scenario) =>
        RunFieldWorkflowAsync(true, prepaid: true, supplement: true, rentalSupplementGatewayScenario: scenario);

    [Fact]
    public Task B942_zero_balance_acceptance_with_synchronized_test_basis_activates_without_checkout() =>
        RunFieldWorkflowAsync(true, prepaid: true, withTestBasis: true);

    [Theory]
    [InlineData("DECLINED", true, false)]
    [InlineData("UNREACHABLE", false, false)]
    [InlineData("DECLINED", true, true)]
    public Task B942_cancels_expired_signed_rental_and_preserves_retrieval_inventory(string contactOutcome, bool newTerms, bool legacyFee) =>
        RunFieldWorkflowAsync(true, cancellationOutcome: contactOutcome, cancellationWithNewTerms: newTerms, legacyCropFlex: legacyFee);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task B942_balance_exposes_configuration_failure_or_recovers_same_checkout(bool loseResponse) =>
        RunFieldWorkflowAsync(true, balanceRecovery: loseResponse ? "LostResponse" : "Unconfigured");

    public async Task<(int JobId, string TechnicianEmail)> PrepareBrowserReturnVisitAsync()
    {
        (int JobId, string TechnicianEmail)? fixture = null;
        await RunFieldWorkflowAsync(false, beforeReturnSchedule: (jobId, email) => fixture = (jobId, email));
        return fixture ?? throw new InvalidOperationException("Expected an approved installation awaiting a return visit.");
    }

    public async Task<(int JobId, int ContractId)> PrepareBrowserAcceptanceAsync()
    {
        (int JobId, int ContractId)? fixture = null;
        await RunFieldWorkflowAsync(true, beforeCustomerAcceptance: (jobId, contractId) => fixture = (jobId, contractId));
        return fixture ?? throw new InvalidOperationException("Expected a rental awaiting customer acceptance.");
    }

    [Fact]
    public Task Confirmed_scope_allows_serial_submission_before_admin_handover() =>
        RunFieldWorkflowAsync(false, useConfirmedHold: true);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public Task B03_allocate_once_and_issue_only_at_pickup(int scenario) =>
        RunFieldWorkflowAsync(false, b03: scenario);

    [Fact]
    public Task Mf012_affected_installation_after_pickup_uses_future_acceptance_deadline() =>
        RunFieldWorkflowAsync(false, b03: 15);

    [Fact]
    public Task Mf01_transfer_races_departure_after_pickup() => RunFieldWorkflowAsync(false, b03: 13);

    [Fact]
    public Task Mf01_transfer_races_time_change_after_pickup() => RunFieldWorkflowAsync(false, b03: 14);

    [Fact]
    public Task Mf01_reassign_after_pickup_and_expiry() => RunFieldWorkflowAsync(false, b03: 12);

    [Fact]
    public Task Mf01_reassign_after_pickup_and_decline() => RunFieldWorkflowAsync(false, b03: 11);

    [Fact]
    public Task Mf01_reschedule_before_and_after_pickup_preserves_stock_and_pdf() => RunFieldWorkflowAsync(false, b03: 10);

    private async Task RunFieldWorkflowAsync(bool customerAcceptance, bool prepaid = false, bool supplement = false, bool zeroService = false,
        string? edge = null, bool expansion = false, bool registerGatewayDuringConfiguration = false,
        bool registerGatewayDuringExpansion = false, int rentalSupplementGatewayScenario = 0,
        bool conflictingCustomerDecision = false, bool stopAfterDecisionRace = false,
        string? cancellationOutcome = null, bool cancellationWithNewTerms = true, bool withTestBasis = false, string? balanceRecovery = null,
        Action<int, int>? beforeCustomerAcceptance = null, Action<int, string>? beforeReturnSchedule = null,
        bool forceSupplementOrderCollision = false, bool legacyCropFlex = true, bool useConfirmedHold = false, int? b03 = null)
    {
        var code = Guid.NewGuid().ToString("N");
        const string ownerEmail = "owner@example.com";
        var (proposalId, zoneId, holdId) = await SeedPaidAsync(ownerEmail, prepaid: prepaid, months: prepaid ? 9 : 3, legacyCropFlex: legacyCropFlex);
        var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider
        {
            IsConfigured = balanceRecovery != "Unconfigured",
            LoseFirstResponse = balanceRecovery == "LostResponse"
        };
        // Freeze once: workflow milestones must not move with CI wall-clock time.
        var clock = new TestClock { FixedUtcNow = DateTimeOffset.UtcNow };
        using var routed = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            if (output is not null) services.AddSingleton<ILoggerProvider>(new RequestErrorOutput(output));
            services.AddSingleton<ISiteVisitRoutingClient, AsymmetricRouting>();
            services.AddSingleton<IPayOsClient>(provider);
            services.AddSingleton<TimeProvider>(clock);
        }));
        HttpClient CreateRoutedClient() => routed.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        using var admin = await LoginAsync("admin@example.com", CreateRoutedClient());
        var (techId, technician) = await TechnicianAsync(admin, CreateRoutedClient());
        var (otherTechId, outsider) = await TechnicianAsync(admin);
        using var tech = technician;
        using var other = outsider;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        int lineId, typeId;
        await using (var seed = factory.Services.CreateAsyncScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            var proposal = await db.DeviceProposals.Include(x => x.Lines).SingleAsync(x => x.Id == proposalId);
            var source = await db.Set<OnlineConsultationReport>().SingleAsync(x => x.Id == proposal.SourceReportId);
            var node = System.Text.Json.Nodes.JsonNode.Parse(source.ContentJson)!;
            node["zones"]![0]!["boundary"] = System.Text.Json.Nodes.JsonNode.Parse("""{"type":"Polygon","coordinates":[[[105.9,9.9],[106.1,9.9],[106.1,10.1],[105.9,10.1],[105.9,9.9]]]}""");
            source.ContentJson = node.ToJsonString();
            var hold = await db.Set<RentalStockHold>().Include(x => x.Lines).SingleAsync(x => x.Id == holdId);
            typeId = hold.Lines.Single().InventoryDeviceTypeId;
            var type = await db.Set<InventoryDeviceType>().FindAsync(typeId);
            var product = new PublicContent { Kind = PublicContentKind.DEVICE, Title = "Thiết bị thử", InventoryDeviceTypeId = typeId };
            var import = new StockImport { ActorId = source.ReviewerId!.Value, CreatedAt = clock.GetUtcNow() };
            import.Devices.Add(new() { ProductId = typeId, DeviceCode = code + "-main", Status = InventoryDeviceStatus.Available });
            import.Devices.Add(new() { ProductId = typeId, DeviceCode = code + "-replacement", Status = InventoryDeviceStatus.Available });
            if (b03 is 5 or 8)
                foreach (var suffix in new[] { "-extra", "-other" })
                    import.Devices.Add(new() { ProductId = typeId, DeviceCode = code + suffix, Status = InventoryDeviceStatus.Available });
            db.AddRange(product, import, new SensorType { Code = code, Name = "Kênh thử", Unit = "°C" });
            await db.SaveChangesAsync();
            var line = proposal.Lines.Single();
            lineId = line.Id;
            line.PublicContentId = product.Id;
            var plan = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!, json)!.Single();
            proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(new[] { plan with { Devices =
                [new ApprovedRentalDevice(new(product.Id, 1, "Trong vườn", "Cảm biến",
                    MonthlyRentVnd: 55000, Sku: type!.Sku, MeasurementsJson: JsonSerializer.Serialize(new[] { code }),
                    InventoryDeviceTypeId: typeId), plan.RentalTotalVnd)] } }, json);
            await db.SaveChangesAsync();
        }
        var dossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{proposalId}/confirm-paid", new ConfirmPaidDossier(1)));
        var requestId = dossier.GetProperty("installationRequestId").GetInt32();
        var appointment = clock.GetUtcNow().AddHours(3);
        var supplementAppointment = NextFieldAppointment(appointment);
        var trip = new InstallationTripRequest(await SeedOfficeAsync(), appointment, b03 == 15 ? 30 : 0, 30);
        var assignmentRequest = new JobAssignmentRequest(techId, appointment, "B09", Trip: trip);
        var assignmentPath = $"/api/installation-requests/{requestId}/jobs";
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(assignmentPath, assignmentRequest)).StatusCode);
        using var signingOwner = await LoginAsync(ownerEmail, routed.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        }));
        var contract = await PublishAndSignAsync(admin, signingOwner, requestId, other, afterTermsSaved: cancellationWithNewTerms ? null : async () =>
        {
            await using var termsScope = factory.Services.CreateAsyncScope();
            var termsDb = termsScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var version = await termsDb.Set<RentalTermsVersion>().OrderByDescending(x => x.Id).FirstAsync();
            version.NonPaymentForfeiture = false;
            await termsDb.SaveChangesAsync();
        });
        var originalPdf = await signingOwner.GetByteArrayAsync(contract + "/documents/1");
        Assert.Equal(HttpStatusCode.Forbidden, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
        var job = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-requests/{requestId}/jobs",
            assignmentRequest));
        var jobId = job.GetProperty("id").GetInt32();
        var root = $"/api/installation-jobs/{jobId}";
        var field = root + "/field-work";
        var stock = root + "/stock-preparation";
        async Task<JsonElement> Work() => await ReadAsync(await tech.GetAsync(field));
        async Task<int> Revision() => (await Work()).GetProperty("revision").GetInt32();
        async Task ScheduleTripAsync(InstallationTripRequest requestedTrip)
        {
            var before = await Work();
            var revision = before.GetProperty("revision").GetInt32();
            using var response = await admin.PostAsJsonAsync(field + "/trip/schedule", new FieldSchedule(revision, requestedTrip));
            Assert.True(response.StatusCode == HttpStatusCode.NoContent,
                $"Schedule expected 204, got {(int)response.StatusCode}; edge={edge ?? "normal"}; " +
                $"now={clock.GetUtcNow():O}; appointment={requestedTrip.AppointmentAt:O}; revision={revision}; " +
                $"status={before.GetProperty("status").GetString()}; trips={before.GetProperty("trips").GetRawText()}; " +
                $"body={await response.Content.ReadAsStringAsync()}");
        }
        async Task<HttpStatusCode> Action(string action, EvidenceImageData[]? images = null) =>
            (await tech.PostAsJsonAsync(field + "/trip/" + action, new FieldVersion(await Revision(), images))).StatusCode;
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(field)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
        using var accepted = await tech.PostAsJsonAsync(root + "/assignment-response", new JobResponseRequest(1, true, null));
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        var initialRevision = await Revision();
        if (b03 is int scenario)
        {
            var count = scenario == 5 ? 3 : scenario is 8 or 9 ? 1 : scenario <= 2 ? scenario : 0;
            var request = new RequestStockQuantities(initialRevision, [new(typeId, count)]);
            var pendingView = await ReadAsync(await tech.PostAsJsonAsync(stock + "/quantities", request));
            var report = pendingView.GetProperty("report");
            Assert.Equal("AllocationPending", report.GetProperty("status").GetString());
            var id = report.GetProperty("id").GetInt32();
            Assert.Equal(id, (await ReadAsync(await tech.PostAsJsonAsync(stock + "/quantities", request)))
                .GetProperty("report").GetProperty("id").GetInt32());
            var path = $"/api/admin/inventory/stock-requests/{id}/review";
            var approval = new ReviewStockPreparation(1, true, null, await Revision());
            var queue = await ReadAsync(await admin.GetAsync("/api/installation-jobs/pending-tasks?pageSize=100"));
            Assert.Contains(queue.EnumerateArray(), item => item.GetProperty("action").GetString() == "ALLOCATE" &&
                item.GetProperty("reportId").GetInt32() == id);
            if (scenario == 6)
            {
                await using var scope = factory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var service = new ServiceJob { TechnicianId = techId, Type = ServiceJobType.REPAIR,
                    Status = ServiceJobStatus.ASSIGNED, ScheduledAt = appointment.AddDays(5),
                    ScheduledEndAt = appointment.AddDays(5).AddHours(1), CreatedAt = clock.GetUtcNow(),
                    Incident = new DeviceIncident { FarmId = await db.InstallationRequests.Where(x => x.Id == requestId)
                        .Select(x => x.Farm.Id).SingleAsync(), ReporterId = techId, DeviceCode = code,
                        Description = "MF03", ReportedAt = clock.GetUtcNow() } };
                db.Add(service);
                await db.SaveChangesAsync();
                var material = new ServiceMaterialRequest { JobId = service.Id, ClientRequestId = code, Status = ServiceMaterialStatus.IssuePending };
                db.Add(material);
                await db.SaveChangesAsync();
                db.Add(new ServiceMaterialVersion { RequestId = material.Id, SubmittedById = techId, Version = 1, Reason = "MF03", SubmittedAt = clock.GetUtcNow() });
                db.Add(new ServiceMaterialLine { RequestId = material.Id, Version = 1, ProductId = typeId, Quantity = 1 });
                db.Add(new ServiceMaterialSerial { RequestId = material.Id, Version = 1, ProductId = typeId, SelectedById = techId,
                    SelectedAt = clock.GetUtcNow(), InventoryDeviceId = await db.Set<InventoryDevice>().Where(d => d.DeviceCode == code + "-main").Select(d => d.Id).SingleAsync() });
                await db.SaveChangesAsync();
            }
            async Task CheckStock(int locked, int issued)
            {
                await using var scope = factory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.Equal(locked, await db.Set<InstallationStockSerial>().CountAsync(s => s.ReportId == id && s.ReleasedAt == null));
                Assert.Equal(issued, await db.Set<StockMovement>().CountAsync(m => m.InstallationStockReportId == id && m.Status == InventoryDeviceStatus.Issued));
            }
            if (scenario == 2)
            {
                var shortage = await admin.PostAsJsonAsync(path, approval);
                Assert.Equal(HttpStatusCode.Conflict, shortage.StatusCode);
                Assert.Contains("thiếu", await shortage.Content.ReadAsStringAsync());
                await CheckStock(0, 0);
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path, approval with { Approve = false, Reason = "Thiếu" })).StatusCode);
                return;
            }
            foreach (var result in await Task.WhenAll(admin.PostAsJsonAsync(path, approval), admin.PostAsJsonAsync(path, approval)))
                Assert.True(result.StatusCode == HttpStatusCode.NoContent, await result.Content.ReadAsStringAsync());
            await CheckStock(count + 1, 0);
            var allocated = await ReadAsync(await tech.GetAsync(stock));
            if (scenario == 6)
                Assert.Equal(code + "-replacement", allocated.GetProperty("report").GetProperty("entries")[0].GetProperty("serials")[0].GetString());
            Assert.Equal("Allocated", allocated.GetProperty("report").GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
            if (scenario == 10)
            {
                var endpoint = $"/api/mf01/schedules/installation/{jobId}";
                var at = appointment.AddDays(2);
                var ask = new { expectedRevision = await Revision(), expectedEventId = 0, note = "Khách cần đổi giờ" };
                Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync(endpoint + "/request", ask)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(endpoint + "/request", ask)).StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(endpoint + "/request", ask)).StatusCode);
                var board = await ReadAsync(await tech.GetAsync($"/api/mf01/schedules?kind=installation&id={jobId}"));
                var item = board.GetProperty("items")[0];
                Assert.Equal("WAITING_RESCHEDULE", item.GetProperty("scheduleCondition").GetString());
                foreach (var client in new[] { admin, tech })
                {
                    var schedule = (await ReadAsync(await client.GetAsync(root))).GetProperty("schedule");
                    Assert.Equal("WAITING_RESCHEDULE", schedule.GetProperty("scheduleCondition").GetString());
                    Assert.Equal(client == tech, schedule.GetProperty("canReschedule").GetBoolean());
                    Assert.Equal(client == admin, schedule.GetProperty("canReassign").GetBoolean());
                }
                Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(endpoint)).StatusCode);
                Assert.True(item.GetProperty("canReschedule").GetBoolean());
                Assert.False(item.GetProperty("canDepart").GetBoolean());
                var requestTime = new { expectedRevision = await Revision(), expectedEventId = item.GetProperty("eventId").GetInt64(),
                    outcome = "AGREED", appointmentAt = at };
                Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(endpoint + "/confirm", requestTime)).StatusCode);
                var preview = await ReadAsync(await tech.PostAsJsonAsync(endpoint + "/preview", requestTime));
                Assert.Equal(at, preview.GetProperty("appointmentAt").GetDateTimeOffset());
                await ReadAsync(await tech.PostAsJsonAsync(endpoint + "/confirm", requestTime));
                Assert.Equal("RESCHEDULED", (await ReadAsync(await admin.GetAsync(endpoint))).GetProperty("scheduleCondition").GetString());
                Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(endpoint + "/confirm", requestTime)).StatusCode);
                await CheckStock(1, 0);
                var pendingPickup = new ConfirmStockPickup(await Revision(), id, true);
                Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(stock + "/receive", pendingPickup)).StatusCode);
                clock.FixedUtcNow = preview.GetProperty("workStartAt").GetDateTimeOffset().AddSeconds(1);
                await ReadAsync(await tech.PostAsJsonAsync(stock + "/receive", pendingPickup));
                await CheckStock(1, 1);
                await using var timeScope = factory.Services.CreateAsyncScope();
                var context = timeScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var issuedBoard = await ReadAsync(await tech.GetAsync($"/api/mf01/schedules?kind=installation&id={jobId}"));
                Assert.Equal(techId, issuedBoard.GetProperty("items")[0].GetProperty("responsibleId").GetInt32());
                Assert.True(issuedBoard.GetProperty("items")[0].GetProperty("canDepart").GetBoolean());
                var entry = await context.Set<Mf01ScheduleEvent>().SingleAsync(e => e.Kind == "installation" && e.ResourceId == jobId && e.Action == "AGREED");
                var moved = await ReadAsync(await tech.PostAsJsonAsync(endpoint + "/confirm", new { expectedRevision = await Revision(),
                    expectedEventId = entry.Id, outcome = "AGREED", appointmentAt = at.AddDays(1) }));
                await CheckStock(1, 1);
                Assert.Equal(originalPdf, await signingOwner.GetByteArrayAsync(contract + "/documents/1"));
                clock.FixedUtcNow = moved.GetProperty("appointmentAt").GetDateTimeOffset();
                Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
                return;
            }
            if (scenario == 7)
            {
                var next = assignmentRequest with { ExpectedRevision = await Revision(), TechnicianId = otherTechId };
                await ReadAsync(await admin.PostAsJsonAsync(root + "/assignment", next));
                await CheckStock(1, 0);
                Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync(stock)).StatusCode);
                var invitation = await ReadAsync(await other.GetAsync(root));
                Assert.Equal(HttpStatusCode.NoContent, (await other.PostAsJsonAsync(root + "/assignment-response",
                    new JobResponseRequest(invitation.GetProperty("revision").GetInt32(), true, null))).StatusCode);
                Assert.Equal("Allocated", (await ReadAsync(await other.GetAsync(stock))).GetProperty("report").GetProperty("status").GetString());
                var received = await ReadAsync(await other.PostAsJsonAsync(stock + "/receive",
                    new ConfirmStockPickup((await ReadAsync(await other.GetAsync(root))).GetProperty("revision").GetInt32(), id, true)));
                Assert.Equal("READY_TO_TRAVEL", received.GetProperty("jobStatus").GetString());
                await CheckStock(1, 1);
                return;
            }
            if (scenario == 3)
            {
                var cancel = approval with { ExpectedJobRevision = await Revision(), CancelAllocation = true, Approve = false, Reason = "Đổi lịch" };
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path, cancel)).StatusCode);
                await CheckStock(0, 0);
                var resubmitted = await ReadAsync(await tech.PostAsJsonAsync(stock + "/quantities", new RequestStockQuantities(await Revision(), [])));
                Assert.Equal(2, resubmitted.GetProperty("report").GetProperty("version").GetInt32());
                return;
            }
            if (scenario is 8 or 9)
            {
                var codes = allocated.GetProperty("report").GetProperty("entries").EnumerateArray()
                    .SelectMany(e => e.GetProperty("serials").EnumerateArray()).Select(x => x.GetString()!).ToArray();
                var items = new StockDiscrepancyItem[] { new(codes[0], "Thiếu"), new(codes[1], "Hỏng") };
                var batch = new StockDiscrepancy(await Revision(), id, Items: items);
                var flag = stock + "/discrepancy";
                Assert.False((await tech.PostAsJsonAsync(flag, batch with { Items = [items[0], items[0]] })).IsSuccessStatusCode);
                Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(flag, batch with { Items = [items[0], new("unknown", "Hỏng")] })).StatusCode);
                var blocked = await ReadAsync(await tech.PostAsJsonAsync(flag, batch));
                Assert.Equal("PickupBlocked", blocked.GetProperty("report").GetProperty("status").GetString());
                foreach (var reportedCode in codes) Assert.Contains(reportedCode, blocked.GetProperty("pickupIssue").GetString());
                Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(flag, batch)).StatusCode);
                var swap = approval with { ExpectedJobRevision = await Revision(), ResolveDiscrepancy = true };
                using var resolved = await admin.PostAsJsonAsync(path, swap);
                await CheckStock(2, 0);
                if (scenario == 9)
                {
                    Assert.Equal(HttpStatusCode.Conflict, resolved.StatusCode);
                    Assert.Equal("PickupBlocked", (await ReadAsync(await tech.GetAsync(stock))).GetProperty("report").GetProperty("status").GetString());
                    return;
                }
                Assert.True(resolved.IsSuccessStatusCode, await resolved.Content.ReadAsStringAsync());
                var swappedEntries = (await ReadAsync(await tech.GetAsync(stock))).GetProperty("report").GetProperty("entries");
                var replacements = swappedEntries.EnumerateArray().SelectMany(e => e.GetProperty("serials").EnumerateArray()).Select(x => x.GetString()).ToArray();
                Assert.Equal(2, replacements.Distinct().Count());
                Assert.Empty(replacements.Intersect(codes));
            }
            if (scenario == 4)
            {
                var bad = allocated.GetProperty("report").GetProperty("entries")[0].GetProperty("serials")[0].GetString()!;
                await ReadAsync(await tech.PostAsJsonAsync(stock + "/discrepancy", new StockDiscrepancy(await Revision(), id, bad, "Hỏng")));
                var swap = approval with { ExpectedJobRevision = await Revision(), ResolveDiscrepancy = true };
                using var resolved = await admin.PostAsJsonAsync(path, swap);
                Assert.True(resolved.IsSuccessStatusCode, await resolved.Content.ReadAsStringAsync());
                await CheckStock(1, 0);
            }
            var receipt = new ConfirmStockPickup(await Revision(), id, true);
            var estimate = allocated.GetProperty("serialEntryOpensAt").GetDateTimeOffset();
            var pickup = scenario == 1 ? estimate.AddDays(1) : scenario == 5 ? estimate.AddSeconds(1) : estimate.AddHours(-1);
            var thirdTech = scenario is 11 or 12 ? await TechnicianAsync(admin, CreateRoutedClient()) : default;
            using var receiver = thirdTech.Client;
            clock.FixedUtcNow = pickup;
            Assert.True((await ReadAsync(await tech.GetAsync(stock))).GetProperty("canReceiveEquipment").GetBoolean());
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(stock + "/receive", receipt)).StatusCode);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var received = await ReadAsync(await tech.PostAsJsonAsync(stock + "/receive", receipt));
                Assert.Equal("READY_TO_TRAVEL", received.GetProperty("jobStatus").GetString());
                Assert.Equal(pickup, received.GetProperty("receivedAt").GetDateTimeOffset());
                clock.FixedUtcNow = pickup.AddMinutes(1);
            }
            await CheckStock(count + 1, count + 1);
            if (scenario == 15)
            {
                await using var overnightScope = factory.Services.CreateAsyncScope();
                var store = overnightScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var nextJob = await store.InstallationJobs.Include(j => j.InstallationRequest).SingleAsync(j => j.Id == jobId);
                clock.FixedUtcNow = nextJob.TripStartAt!.Value.AddMinutes(5);
                var yesterday = clock.GetUtcNow().AddDays(-1);
                var assignedEngineer = await store.Users.SingleAsync(u => u.Email == "engineer@example.com");
                var earlierLead = new Consultation { CustomerName = "Chuyến trước", Email = ownerEmail,
                    OwnerId = nextJob.InstallationRequest.OwnerId, EngineerId = assignedEngineer.Id, CreatedAt = yesterday };
                var earlierSurvey = new FarmSurvey { Consultation = earlierLead, EngineerId = assignedEngineer.Id,
                    FarmName = "Vườn 1", FarmLocation = "Cần Thơ", CreatedAt = yesterday, Revision = 1 };
                var prior = new InstallationJob
                {
                    InstallationRequest = new InstallationRequest
                    {
                        Proposal = new DeviceProposal { Consultation = earlierLead, Survey = earlierSurvey,
                            CreatedByUserId = assignedEngineer.Id, CreatedAt = yesterday, Revision = 1,
                            Status = ProposalStatus.DEPOSIT_CONFIRMED },
                        FarmId = nextJob.InstallationRequest.FarmId, OwnerId = nextJob.InstallationRequest.OwnerId,
                        SubmittedByUserId = nextJob.InstallationRequest.OwnerId, SubmittedAt = yesterday,
                        Status = InstallationRequestStatus.APPROVED
                    },
                    TechnicianId = techId, ScheduledAt = yesterday, ScheduledEndAt = yesterday.AddHours(1),
                    Status = InstallationJobStatus.IN_PROGRESS, CreatedAt = yesterday
                };
                store.Add(prior);
                await store.SaveChangesAsync();
                var priorTrip = new InstallationTrip { JobId = prior.Id, TechnicianId = techId,
                    Number = 1, PlanJson = "{}", DepartedAt = yesterday };
                store.Add(priorTrip);
                await store.SaveChangesAsync();
                var endpoint = $"/api/mf01/schedules/installation/{jobId}";
                var view = await ReadAsync(await admin.GetAsync(endpoint));
                Assert.True(view.GetProperty("requiresReplacementPlan").GetBoolean());
                Assert.True(view.GetProperty("canReassign").GetBoolean());
                Assert.Equal("AFFECTED", (await ReadAsync(await tech.GetAsync(endpoint))).GetProperty("scheduleCondition").GetString());
                Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
                var replace = assignmentRequest with { ExpectedRevision = await Revision(), TechnicianId = otherTechId,
                    ReplacementPreparationMinutes = 10, Note = "Đã xác nhận KTV B sẵn sàng" };
                var invitation = await ReadAsync(await admin.PostAsJsonAsync(root + "/assignment", replace));
                Assert.True(invitation.GetProperty("acceptanceDeadlineAt").GetDateTimeOffset() > clock.GetUtcNow());
                Assert.Equal(techId, (await ReadAsync(await admin.GetAsync(endpoint))).GetProperty("responsibleId").GetInt32());
                Assert.Equal(HttpStatusCode.NoContent, (await other.PostAsJsonAsync(root + "/assignment-response",
                    new JobResponseRequest(invitation.GetProperty("revision").GetInt32(), true, null))).StatusCode);
                Assert.Equal(otherTechId, (await ReadAsync(await admin.GetAsync(endpoint))).GetProperty("responsibleId").GetInt32());
                await store.Entry(priorTrip).ReloadAsync();
                Assert.Equal(techId, priorTrip.TechnicianId);
                Assert.Null(priorTrip.ReturnedAt);
                await CheckStock(1, 1);
                return;
            }
            if (scenario is 13 or 14)
            {
                var revision = await Revision();
                var move = scenario == 13
                    ? tech.PostAsJsonAsync(field + "/trip/depart", new FieldVersion(revision))
                    : tech.PostAsJsonAsync($"/api/mf01/schedules/installation/{jobId}/confirm",
                        new { expectedRevision = revision, expectedEventId = 0, outcome = "AGREED", appointmentAt = appointment.AddDays(1) });
                var race = await Task.WhenAll(move, admin.PostAsJsonAsync(root + "/assignment",
                    assignmentRequest with { ExpectedRevision = revision, TechnicianId = otherTechId }));
                Assert.Single(race, result => result.IsSuccessStatusCode);
                Assert.Single(race, result => result.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden);
                await CheckStock(1, 1);
                await using var raceScope = factory.Services.CreateAsyncScope();
                var raceDb = raceScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var currentJob = await raceDb.InstallationJobs.SingleAsync(x => x.Id == jobId);
                Assert.Equal(revision + 1, currentJob.Revision);
                Assert.Equal(race[0].IsSuccessStatusCode ? techId : otherTechId, currentJob.TechnicianId);
                Assert.Equal(race[0].IsSuccessStatusCode && scenario == 13, await raceDb.Set<InstallationTrip>()
                    .AnyAsync(x => x.JobId == jobId && x.DepartedAt != null));
                return;
            }
            if (scenario is 11 or 12)
            {
                async Task<int> AdminRevision() => (await ReadAsync(await admin.GetAsync(root))).GetProperty("revision").GetInt32();
                var second = assignmentRequest with { ExpectedRevision = await Revision(), TechnicianId = otherTechId };
                await ReadAsync(await admin.PostAsJsonAsync(root + "/assignment", second));
                Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync(stock)).StatusCode);
                await CheckStock(1, 1);
                if (scenario == 12)
                {
                    clock.FixedUtcNow = appointment.AddSeconds(1);
                    var changed = appointment.AddDays(1);
                    second = second with { ScheduledAt = changed, Trip = trip with { AppointmentAt = changed } };
                    Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(root + "/assignment",
                        second with { ExpectedRevision = await AdminRevision(), TechnicianId = thirdTech.Id })).StatusCode);
                    second = second with { CustomerAgreedToNewTime = true };
                }
                else
                {
                    var decline = await other.PostAsJsonAsync(root + "/assignment-response",
                        new JobResponseRequest(await AdminRevision(), false, "Bận lịch"));
                    Assert.True(decline.IsSuccessStatusCode, await decline.Content.ReadAsStringAsync());
                }
                var thirdId = thirdTech.Id;
                await ReadAsync(await admin.PostAsJsonAsync(root + "/assignment",
                    second with { ExpectedRevision = await AdminRevision(), TechnicianId = thirdId }));
                Assert.Equal(HttpStatusCode.NoContent, (await receiver!.PostAsJsonAsync(root + "/assignment-response",
                    new JobResponseRequest(await AdminRevision(), true, null))).StatusCode);
                await CheckStock(1, 1);
                await using var transferScope = factory.Services.CreateAsyncScope();
                var transferDb = transferScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var events = await transferDb.Set<Mf01ScheduleEvent>().Where(e => e.Kind == "installation" && e.ResourceId == jobId)
                    .OrderBy(e => e.Id).ToListAsync();
                Assert.Equal(new int?[] { techId, techId, techId, thirdId }, events.Select(e => e.ResponsibleId));
                Assert.Equal(techId, (await transferDb.Set<InstallationStockReport>().SingleAsync(r => r.Id == id)).TechnicianId);
                if (scenario == 12) clock.FixedUtcNow = pickup.AddDays(1);
                Assert.Equal(HttpStatusCode.NoContent, (await receiver!.PostAsJsonAsync(field + "/trip/depart",
                    new FieldVersion(await AdminRevision()))).StatusCode);
                return;
            }
            if (scenario == 5)
            {
                Assert.Equal(HttpStatusCode.NoContent, await Action("depart"));
                await using var scope = factory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var returningTrip = await db.Set<InstallationTrip>().SingleAsync(t => t.JobId == jobId);
                returningTrip.ArrivedAt = returningTrip.InstallationStartedAt = returningTrip.InstallationCompletedAt = clock.GetUtcNow();
                await db.SaveChangesAsync();
                Assert.Equal(HttpStatusCode.NoContent, await Action("start-return"));
                var rows = (await Work()).GetProperty("stockReturns").EnumerateArray().ToArray();
                Assert.Equal(4, rows.Length);
                var good = 0;
                var items = rows.Select(row => new FieldStockReturn(row.GetProperty("serialId").GetInt32(),
                    !row.GetProperty("canReturnGood").GetBoolean() ? "missing" : good++ < 2 ? "good" : "damaged", "Sự cố")).ToArray();
                using var returned = await tech.PostAsJsonAsync(field + "/trip/finish-return", new FieldVersion(await Revision(), StockReturns: items));
                Assert.True(returned.IsSuccessStatusCode, await returned.Content.ReadAsStringAsync());
                await CheckStock(4, 4);
                Assert.Equal(4, (await Work()).GetProperty("warehousePending").GetArrayLength());
                using var batch = await admin.PostAsJsonAsync(field + "/devices/receive-batch", new FieldVersion(await Revision(), StockReturns: items));
                Assert.True(batch.IsSuccessStatusCode, await batch.Content.ReadAsStringAsync());
                await CheckStock(0, 4);
                var summary = (await Work()).GetProperty("stockSummary");
                Assert.Equal(4, summary.GetProperty("received").GetInt32());
                Assert.Equal(0, summary.GetProperty("pending").GetInt32());
                Assert.Equal(1, summary.GetProperty("missing").GetInt32());
                Assert.Equal(1, summary.GetProperty("damaged").GetInt32());
                var states = await db.Set<InventoryDevice>().Where(d => d.ProductId == typeId).Select(d => d.Status).ToListAsync();
                Assert.Equal(2, states.Count(s => s == InventoryDeviceStatus.Available));
                Assert.Contains(InventoryDeviceStatus.WaitingRepair, states);
                Assert.Contains(InventoryDeviceStatus.Damaged, states);
            }
            return;
        }
        if (useConfirmedHold)
        {
            var view = await ReadAsync(await tech.GetAsync(stock));
            Assert.True(view.GetProperty("canUseConfirmedHold").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(stock + "/quantities",
                new RequestStockQuantities(initialRevision, [new(typeId, 1, "Spare")], true))).StatusCode);
            Assert.Equal(initialRevision, await Revision());
        }
        // Replay the two pre-B03 persisted formats. Fresh requests now always require Admin approval.
        await using (var legacy = factory.Services.CreateAsyncScope())
        {
            var db = legacy.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Add(new InstallationStockReport
            {
                JobId = jobId, HoldId = holdId, TechnicianId = techId, Version = 1, SubmittedAt = clock.GetUtcNow(),
                Status = useConfirmedHold ? InstallationStockReportStatus.QuantityApproved : InstallationStockReportStatus.QuantityPending,
                ReviewedAt = useConfirmedHold ? clock.GetUtcNow() : null,
                EntriesJson = useConfirmedHold ? JsonSerializer.Serialize(new[] { new { proposalLineId = lineId, typeId, zoneId,
                    scope = "ZONE", quantity = 1, source = "CONFIRMED_HOLD", serials = Array.Empty<string>() } }) : "[]"
            });
            await db.SaveChangesAsync();
        }
        var quantityRequest = await ReadAsync(await tech.GetAsync(stock));
        var quantityReport = quantityRequest.GetProperty("report");
        if (useConfirmedHold)
        {
            Assert.Equal("QuantityApproved", quantityReport.GetProperty("status").GetString());
            Assert.Equal(holdId, quantityRequest.GetProperty("authorizedHoldId").GetInt32());
            Assert.Equal("ACCEPTED", quantityRequest.GetProperty("jobStatus").GetString());
            Assert.Empty(quantityReport.GetProperty("entries").EnumerateArray());
            Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(stock + "/quantities",
                new RequestStockQuantities(await Revision(), [], true))).StatusCode);
        }
        else
        {
            Assert.Equal("QuantityPending", quantityReport.GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{quantityReport.GetProperty("id").GetInt32()}/review",
                new ReviewStockPreparation(quantityReport.GetProperty("version").GetInt32(), true, null))).StatusCode);
        }
        var submitted = await ReadAsync(await tech.PostAsJsonAsync(stock + "/submit",
            new SaveStockPreparation(await Revision(), [new(lineId, typeId, [code + "-main"])], null)));
        var stockReport = submitted.GetProperty("report");
        var reviewPath = $"/api/admin/inventory/stock-requests/{stockReport.GetProperty("id").GetInt32()}/review";
        var issueVersion = stockReport.GetProperty("version").GetInt32();
        var issueRevision = submitted.GetProperty("jobRevision").GetInt32();
        if (useConfirmedHold)
        {
            const string tasks = "/api/installation-jobs/pending-tasks?pageSize=100";
            Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync(tasks)).StatusCode);
            var progress = (await ReadAsync(await tech.GetAsync(root))).GetProperty("progress");
            Assert.Equal("PREPARATION", progress.GetProperty("stage").GetString());
            Assert.Equal("Admin", progress.GetProperty("responsible").GetString());
            var pending = await ReadAsync(await admin.GetAsync(tasks));
            Assert.Contains(pending.EnumerateArray(), task => task.GetProperty("jobId").ToString() == jobId.ToString() &&
                task.GetProperty("action").GetString() == "ISSUE" &&
                task.GetProperty("reportId").GetInt32() == stockReport.GetProperty("id").GetInt32());
        }
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(reviewPath,
            new ReviewStockPreparation(issueVersion, true, null, issueRevision - 1))).StatusCode);
        Assert.Equal(issueRevision, await Revision());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{stockReport.GetProperty("id").GetInt32()}/review",
            new ReviewStockPreparation(stockReport.GetProperty("version").GetInt32(), true, null, issueRevision))).StatusCode);
        var image = new FarmMonitoring.Application.Common.EvidenceImageData("image/png",
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=");
        Assert.Equal(HttpStatusCode.NoContent, await Action("depart"));
        Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
        Assert.Equal(HttpStatusCode.Conflict, await Action("start-installation"));
        Assert.Equal(HttpStatusCode.BadRequest, await Action("arrive"));
        Assert.Equal(HttpStatusCode.NoContent, await Action("arrive", [image]));
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-installation"));
        var work = await Work();
        var serial = work.GetProperty("devices")[0].GetProperty("serialId").GetInt32();
        var survey = work.GetProperty("surveyGeometry");
        var farmKey = survey.GetProperty("farmId").GetInt32();
        var assignedZone = survey.GetProperty("zones")[0].GetProperty("id").GetInt32();
        var referenceZone = survey.GetProperty("zones")[0].GetProperty("boundary").Deserialize<BoundaryPolygon>(json)!;
        static BoundaryPolygon Box(double west, double south, double east, double north) =>
            new("Polygon", [[[west, south], [east, south], [east, north], [west, north], [west, south]]]);
        var actualFarm = Box(105.8, 9.8, 106.2, 10.2);
        var actualZone = Box(105.95, 9.95, 106.08, 10.08);
        var farmShape = new InstallationBoundaryInput(actualFarm, "MANUAL", true);
        var zoneShape = new InstallationBoundaryInput(actualZone, "MANUAL", true);
        var manualPoints = actualZone.Coordinates[0][..^1].Select((point, i) =>
            new FieldBoundaryPoint(point[0], point[1], "MANUAL", Sequence: i + 1)).ToArray();
        var geometry = new InstallationGeometryInput(farmKey, farmShape, [new(assignedZone, zoneShape)]);
        async Task<HttpStatusCode> SaveGeometry(InstallationGeometryInput input, HttpClient? actor = null) =>
            (await (actor ?? tech).PutAsJsonAsync(field + "/reports/draft",
                new FieldReportInput(await Revision(), false, null, null, null, null, input))).StatusCode;
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "channel")], true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await SaveGeometry(geometry, other));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(field + "/reports/draft",
            new FieldReportInput(await Revision() - 1, false, null, null, null, null, geometry))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await SaveGeometry(geometry with { FarmId = farmKey + 1 }));
        Assert.Equal(HttpStatusCode.BadRequest, await SaveGeometry(geometry with { Zones = [new(assignedZone + 1, zoneShape)] }));
        Assert.Equal(HttpStatusCode.BadRequest, await SaveGeometry(geometry with { Zones = [new(assignedZone, zoneShape), new(assignedZone, zoneShape)] }));
        Assert.Equal(HttpStatusCode.BadRequest, await SaveGeometry(geometry with { Zones = [new(assignedZone,
            new InstallationBoundaryInput(referenceZone, "SURVEY_CONFIRMED", false))] }));
        var bowTie = new BoundaryPolygon("Polygon", [[[105.9, 9.9], [106.1, 10.1], [105.9, 10.1], [106.1, 9.9], [105.9, 9.9]]]);
        Assert.Equal(HttpStatusCode.BadRequest, await SaveGeometry(geometry with { Farm = farmShape with { Boundary = bowTie } }));
        Assert.Equal(HttpStatusCode.BadRequest, await SaveGeometry(geometry with { Zones = [new(assignedZone, zoneShape with
            { Boundary = Box(107, 11, 107.1, 11.1) })] }));
        Assert.Equal(HttpStatusCode.NoContent, await SaveGeometry(geometry with { Zones = [new(assignedZone,
            new InstallationBoundaryInput(referenceZone, "SURVEY_CONFIRMED", true))] }));
        Assert.Equal("SURVEY_CONFIRMED", (await Work()).GetProperty("actualGeometry").GetProperty("zones")[0].GetProperty("shape").GetProperty("method").GetString());
        var payload = JsonSerializer.SerializeToNode(new FieldReportInput(await Revision(), false, null, null, null, null,
            geometry with { Zones = [new(assignedZone, zoneShape with { Points = manualPoints })] }), json)!;
        payload["geometry"]!["zones"]![0]!["shape"]!["comparison"] =
            JsonSerializer.SerializeToNode(new { status = "COMPUTED", metrics = new { iouPercent = 100 } });
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(field + "/reports/draft", payload)).StatusCode);
        var saved = (await Work()).GetProperty("actualGeometry");
        var savedZone = saved.GetProperty("zones")[0].GetProperty("shape");
        Assert.Equal("MANUAL", savedZone.GetProperty("method").GetString());
        Assert.Equal(manualPoints, savedZone.GetProperty("points").Deserialize<FieldBoundaryPoint[]>(json));
        static JsonElement ZoneComparison(JsonElement actual) =>
            actual.GetProperty("zones")[0].GetProperty("shape").GetProperty("comparison");
        var comparedZone = ZoneComparison(saved);
        output?.WriteLine("Zone comparison: " + comparedZone.GetRawText());
        Assert.Equal("COMPUTED", comparedZone.GetProperty("status").GetString());
        Assert.Equal("LARGE", comparedZone.GetProperty("tolerance").GetString());
        Assert.Equal(4, comparedZone.GetProperty("points").GetArrayLength());
        Assert.InRange(comparedZone.GetProperty("metrics").GetProperty("iouPercent").GetDouble(), 42.249, 42.251);
        Assert.Equal(comparedZone.GetRawText(), ZoneComparison((await Work()).GetProperty("actualGeometry")).GetRawText());
        Assert.Equal(techId, saved.GetProperty("farm").GetProperty("confirmedBy").GetInt32());
        Assert.True(saved.GetProperty("farm").GetProperty("areaM2").GetDouble() > 0);
        Assert.Equal(JsonValueKind.Null, (await ReadAsync(await admin.GetAsync(field))).GetProperty("actualGeometry").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await signingOwner.GetAsync($"/api/installation-acceptances/{jobId}")).StatusCode);
        var ownerFarm = await ReadAsync(await signingOwner.GetAsync($"/api/farms/{farmKey}"));
        Assert.Equal(JsonValueKind.Null, ownerFarm.GetProperty("boundary").ValueKind);
        var farmView = await ReadAsync(await admin.GetAsync($"/api/farms/{farmKey}"));
        Assert.True(farmView.GetProperty("boundaryReference").GetBoolean());
        var zonePath = $"/api/zones/{assignedZone}";
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(zonePath, new ZoneRequest("Zone đổi", null, null, null, actualZone))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            new FieldSetup(await Revision(), "sensor", code, 9.92m, 106, [new(code, "channel")], true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            new FieldSetup(await Revision(), "sensor", code, 20, 106, [new(code, "channel")], true, null))).StatusCode);
        int? uavGatewayId = null, sensorGatewayId = null;
        if (registerGatewayDuringConfiguration)
        {
            await using var setupScope = routed.Services.CreateAsyncScope();
            var setupDb = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stockSerial = await setupDb.Set<InstallationStockSerial>().Include(x => x.Device).SingleAsync(x => x.Id == serial);
            var tripId = await setupDb.Set<InstallationTrip>().Where(x => x.JobId == jobId).Select(x => x.Id).SingleAsync();
            var uavGateway = new Gateway { Code = code + "-uav-gw", Name = "Farm UAV Gateway", GatewayType = "UAV_GATEWAY", Status = "READY", CreatedAt = clock.GetUtcNow() };
            var sensorGateway = new Gateway { Code = code + "-sensor-gw", Name = "Zone Sensor Gateway", GatewayType = "SENSOR_GATEWAY", Status = "READY", CreatedAt = clock.GetUtcNow() };
            setupDb.Gateways.AddRange(uavGateway, sensorGateway);
            await setupDb.SaveChangesAsync();
            var uavStock = new InventoryDevice { ProductId = stockSerial.Device.ProductId, StockImportId = stockSerial.Device.StockImportId,
                DeviceCode = code + "-uav-gw-stock", Status = InventoryDeviceStatus.Issued };
            var sensorStock = new InventoryDevice { ProductId = stockSerial.Device.ProductId, StockImportId = stockSerial.Device.StockImportId,
                DeviceCode = code + "-sensor-gw-stock", Status = InventoryDeviceStatus.Issued };
            setupDb.Set<InventoryDevice>().AddRange(uavStock, sensorStock);
            await setupDb.SaveChangesAsync();
            var uavGatewaySerial = new InstallationStockSerial { ReportId = stockSerial.ReportId, InventoryDeviceId = uavStock.Id, ProposalLineId = lineId };
            var sensorGatewaySerial = new InstallationStockSerial { ReportId = stockSerial.ReportId, InventoryDeviceId = sensorStock.Id, ProposalLineId = lineId };
            setupDb.Set<InstallationStockSerial>().AddRange(uavGatewaySerial, sensorGatewaySerial);
            await setupDb.SaveChangesAsync();
            setupDb.Set<InstallationDeviceSetup>().AddRange(
                new InstallationDeviceSetup { StockSerialId = uavGatewaySerial.Id, TripId = tripId, ZoneId = assignedZone,
                    GatewayId = uavGateway.Id, Latitude = 10, Longitude = 106, FunctionalCheck = true, ConfiguredAt = clock.GetUtcNow() },
                new InstallationDeviceSetup { StockSerialId = sensorGatewaySerial.Id, TripId = tripId, ZoneId = assignedZone,
                    GatewayId = sensorGateway.Id, Latitude = 10, Longitude = 106, FunctionalCheck = true, ConfiguredAt = clock.GetUtcNow() });
            await setupDb.SaveChangesAsync();
            uavGatewayId = uavGateway.Id;
            sensorGatewayId = sensorGateway.Id;
        }
        var configRevision = await Revision();
        var config = new FieldSetup(configRevision, "sensor", code, 10, 106, [new(code, "channel")], true, null,
            uavGatewayId, sensorGatewayId);
        if (registerGatewayDuringConfiguration)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync(field + $"/devices/{serial}", config)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(field + $"/devices/{serial}", config with
            { UavGatewayId = sensorGatewayId, SensorGatewayId = uavGatewayId })).StatusCode);
        }
        using var configured = await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            config);
        Assert.Equal(HttpStatusCode.NoContent, configured.StatusCode);
        if (!registerGatewayDuringConfiguration)
        {
            await using var pendingMapScope = factory.Services.CreateAsyncScope();
            var pendingMapDb = pendingMapScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var pendingNode = await pendingMapDb.SensorNodes.SingleAsync(x => x.DeviceCode == code);
            Assert.Null(pendingNode.Latitude);
            Assert.Null(pendingNode.Longitude);
            Assert.Equal(BoundaryGeometry.Serialize(referenceZone), pendingMapDb.Zones.Where(x => x.Id == assignedZone)
                .Select(x => x.BoundaryGeoJson).Single());
        }
        if (registerGatewayDuringConfiguration)
        {
            await using (var verifyScope = factory.Services.CreateAsyncScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var registration = await verifyDb.GatewaySensorRegistrations.SingleAsync(x => x.UavGatewayId == uavGatewayId && x.SensorGatewayId == sensorGatewayId);
                Assert.Equal(techId, registration.RegisteredByUserId);
                Assert.Equal(config.ExpectedRevision + 1, await verifyDb.InstallationJobs.Where(x => x.Id == jobId).Select(x => x.Revision).SingleAsync());
            }
            await factory.SeedDeviceCredentialAsync(uavGatewayId!.Value);
            using var device = routed.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            device.DefaultRequestHeaders.Add("X-Gateway-Code", code + "-uav-gw");
            device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
            Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync($"/api/device/gateways/{uavGatewayId}/collection-targets")).StatusCode);
            return;
        }
        Assert.Equal(HttpStatusCode.NoContent, await SaveGeometry(geometry with { Zones = [new(assignedZone, zoneShape with
            { Boundary = Box(106.01, 10.01, 106.08, 10.08) })] }));
        var revisedGeometry = (await Work()).GetProperty("actualGeometry");
        Assert.NotEqual(comparedZone.GetProperty("geometryId").GetString(), ZoneComparison(revisedGeometry).GetProperty("geometryId").GetString());
        Assert.Equal(saved.GetProperty("farm").GetProperty("comparison").GetRawText(),
            revisedGeometry.GetProperty("farm").GetProperty("comparison").GetRawText());
        Assert.Equal(106m, (await Work()).GetProperty("devices")[0].GetProperty("longitude").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), false, null, "Cần sửa vị trí", supplementAppointment, [image]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await SaveGeometry(geometry));
        Assert.False((await Work()).GetProperty("canComplete").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + $"/devices/{serial}/faults",
            new FieldFault(await Revision(), null, "Thiết bị không gửi dữ liệu.", [image]))).StatusCode);
        var partial = new FieldReportInput(await Revision(), false, "Lắp đặt thử", "Một thiết bị lỗi.", supplementAppointment, [image]);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(field + "/reports", partial)).StatusCode);
        geometry = geometry with { ScopeDiscrepancies = [new(null, "Farm measured on site", false),
            new(assignedZone, "Zone measured on site", false)] };
        Assert.Equal(HttpStatusCode.NoContent, await SaveGeometry(geometry));
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports",
            partial with { ExpectedRevision = await Revision() })).StatusCode);
        var sent = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        var pendingSuggestion = await ReadAsync(await admin.GetAsync(field + "/return-visit-suggestion"));
        Assert.Equal("needsScheduling", pendingSuggestion.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, pendingSuggestion.GetProperty("proposedReturnVisitAt").ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), sent, true, null))).StatusCode);
        var fault = (await Work()).GetProperty("faults")[0];
        Assert.False(fault.GetProperty("reserved").GetBoolean());
        Assert.Equal(1, Assert.Single((await Work()).GetProperty("supplementScope").EnumerateArray()).GetProperty("missing").GetInt32());
        var awaitingReturn = await ReadAsync(await tech.GetAsync(field + "/return-visit-suggestion"));
        Assert.Equal("needsScheduling", awaitingReturn.GetProperty("status").GetString());
        Assert.Contains("về HQ", awaitingReturn.GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(field + "/return-visit-suggestion")).StatusCode);
        var from = Uri.EscapeDataString(appointment.AddDays(2).ToString("O"));
        var to = Uri.EscapeDataString(appointment.AddDays(2).AddHours(1).ToString("O"));
        async Task<bool> Free() => (await ReadAsync(await admin.GetAsync($"/api/operations/available-technicians?from={from}&to={to}&installationTrip=true")))
            .GetProperty("technicians").EnumerateArray().Any(x => x.GetProperty("id").GetInt32() == techId);
        Assert.False(await Free());
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-return"));
        Assert.Equal(HttpStatusCode.NoContent, await Action("finish-return"));
        Assert.True(await Free());
        if (beforeReturnSchedule is not null)
        {
            await using var ready = factory.Services.CreateAsyncScope();
            var email = await ready.ServiceProvider.GetRequiredService<AppDbContext>().Users
                .Where(user => user.Id == techId).Select(user => user.Email).SingleAsync();
            beforeReturnSchedule(jobId, email);
            return;
        }
        async Task<(int Trips, int Revision, int Notifications, int Holds, int ReservedFaults)> SuggestionState()
        {
            await using var stateScope = routed.Services.CreateAsyncScope();
            var stateDb = stateScope.ServiceProvider.GetRequiredService<AppDbContext>();
            return (await stateDb.Set<InstallationTrip>().CountAsync(x => x.JobId == jobId),
                await stateDb.InstallationJobs.Where(x => x.Id == jobId).Select(x => x.Revision).SingleAsync(),
                await stateDb.Notifications.CountAsync(), await stateDb.Set<RentalStockHold>().CountAsync(),
                await stateDb.Set<InstallationDeviceFault>().CountAsync(x => x.SupplementReservedAt != null));
        }
        async Task<HttpResponseMessage> Schedule(DateTimeOffset at) => await admin.PostAsJsonAsync(field + "/trip/schedule",
            new FieldSchedule(await Revision(), trip with { AppointmentAt = at }));
        var feasible = await ReadAsync(await admin.GetAsync(field + "/return-visit-suggestion"));
        Assert.Equal("suggested", feasible.GetProperty("status").GetString());
        var beforeConflict = await SuggestionState();
        await using (var inventoryScope = routed.Services.CreateAsyncScope())
        {
            var inventoryDb = inventoryScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var replacementDevice = await inventoryDb.Set<InventoryDevice>().SingleAsync(x => x.DeviceCode == code + "-replacement");
            replacementDevice.Status = InventoryDeviceStatus.Issued;
            await inventoryDb.SaveChangesAsync();
        }
        var noStock = await ReadAsync(await admin.GetAsync(field + "/return-visit-suggestion"));
        Assert.Equal("needsScheduling", noStock.GetProperty("status").GetString());
        Assert.Contains("Kho không đủ", noStock.GetProperty("reason").GetString());
        using var stockConflict = await Schedule(supplementAppointment);
        Assert.Equal(HttpStatusCode.Conflict, stockConflict.StatusCode);
        Assert.Contains("Kho không đủ", (await stockConflict.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(beforeConflict, await SuggestionState());
        await using (var inventoryScope = routed.Services.CreateAsyncScope())
        {
            var inventoryDb = inventoryScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var replacementDevice = await inventoryDb.Set<InventoryDevice>().SingleAsync(x => x.DeviceCode == code + "-replacement");
            replacementDevice.Status = InventoryDeviceStatus.Available;
            await inventoryDb.SaveChangesAsync();
        }
        int conflictServiceId;
        await using (var calendarScope = routed.Services.CreateAsyncScope())
        {
            var calendarDb = calendarScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ownerId = await calendarDb.Users.Where(x => x.Email == ownerEmail).Select(x => x.Id).SingleAsync();
            var incident = new DeviceIncident { FarmId = farmKey, ReporterId = ownerId, DeviceCode = code,
                Description = "Lỗi thiết bị cần kiểm tra.", ReportedAt = clock.GetUtcNow() };
            var conflictService = new ServiceJob { Incident = incident, TechnicianId = techId, Type = ServiceJobType.REPAIR,
                Status = ServiceJobStatus.ASSIGNED, ScheduledAt = supplementAppointment.AddMinutes(-5),
                ScheduledEndAt = supplementAppointment.AddHours(1), CreatedAt = clock.GetUtcNow() };
            calendarDb.Add(conflictService);
            await calendarDb.SaveChangesAsync();
            conflictServiceId = conflictService.Id;
        }
        var busy = await ReadAsync(await tech.GetAsync(field + "/return-visit-suggestion"));
        Assert.Equal("needsScheduling", busy.GetProperty("status").GetString());
        Assert.Contains("công tác hiện trường trong ngày", busy.GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Schedule(supplementAppointment)).StatusCode);
        Assert.Equal(beforeConflict, await SuggestionState());
        await using (var calendarScope = routed.Services.CreateAsyncScope())
        {
            var calendarDb = calendarScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var conflictService = await calendarDb.ServiceJobs.SingleAsync(x => x.Id == conflictServiceId);
            conflictService.Status = ServiceJobStatus.CLOSED;
            await calendarDb.SaveChangesAsync();
        }
        var beforeSuggestions = await SuggestionState();
        var suggestion = await ReadAsync(await admin.GetAsync(field + "/return-visit-suggestion"));
        var repeatedSuggestion = await ReadAsync(await tech.GetAsync(field + "/return-visit-suggestion"));
        Assert.Equal("suggested", suggestion.GetProperty("status").GetString());
        var suggestedAt = suggestion.GetProperty("proposedReturnVisitAt").GetDateTimeOffset();
        Assert.Equal(supplementAppointment.ToUnixTimeMilliseconds(), suggestedAt.ToUnixTimeMilliseconds());
        Assert.Equal(suggestion.GetProperty("proposedReturnVisitAt").GetDateTimeOffset(),
            repeatedSuggestion.GetProperty("proposedReturnVisitAt").GetDateTimeOffset());
        Assert.Equal(beforeSuggestions, await SuggestionState());
        var routing = (AsymmetricRouting)routed.Services.GetRequiredService<ISiteVisitRoutingClient>();
        routing.Fail = true;
        var noRoute = await ReadAsync(await admin.GetAsync(field + "/return-visit-suggestion"));
        routing.Fail = false;
        Assert.Equal("needsScheduling", noRoute.GetProperty("status").GetString());
        Assert.Contains("tuyến đường", noRoute.GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + $"/devices/{serial}/receive", new FieldVersion(await Revision()))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(field + $"/devices/{serial}/receive", new FieldVersion(await Revision()))).StatusCode);
        var revisedAt = supplementAppointment.AddMinutes(30);
        Assert.Equal(HttpStatusCode.Conflict, (await Schedule(revisedAt)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/trip/revise-schedule",
            new FieldDecision(await Revision(), sent, false, "Khách cần đổi giờ quay lại."))).StatusCode);
        Assert.Equal("REWORK", (await Work()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports",
            partial with { ExpectedRevision = await Revision(), ProposedReturnVisitAt = revisedAt })).StatusCode);
        var revisedReport = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        Assert.NotEqual(sent, revisedReport);
        Assert.Equal(HttpStatusCode.Conflict, (await Schedule(revisedAt)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), revisedReport, true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Schedule(supplementAppointment)).StatusCode);
        await ScheduleTripAsync(trip with { AppointmentAt = revisedAt });
        Assert.Equal(HttpStatusCode.Conflict, (await Schedule(revisedAt)).StatusCode);
        await using (var check = routed.Services.CreateAsyncScope())
        {
            var stateDb = check.ServiceProvider.GetRequiredService<AppDbContext>();
            var returnTrip = await stateDb.Set<InstallationTrip>().SingleAsync(x => x.JobId == jobId && x.Number == 2);
            Assert.Equal(revisedReport, returnTrip.SupplementSourceReportId);
            if (edge == "reschedule-trip")
            {
                clock.FixedUtcNow = revisedAt.AddDays(1);
                Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
                await ReadAsync(await tech.PostAsJsonAsync($"/api/mf01/schedules/installation/{jobId}/confirm",
                    new { expectedRevision = await Revision(), expectedEventId = 0, outcome = "AGREED", appointmentAt = revisedAt.AddDays(2) }));
                await stateDb.Entry(returnTrip).ReloadAsync();
                Assert.Equal(revisedReport, returnTrip.SupplementSourceReportId);
                Assert.Null(returnTrip.DepartedAt);
                Assert.Equal(2, await stateDb.Set<InstallationTrip>().CountAsync(t => t.JobId == jobId));
                Assert.Equal(revisedAt.AddDays(2), JsonSerializer.Deserialize<InstallationTripPlan>(returnTrip.PlanJson, json)!.AppointmentAt);
                return;
            }
            var channels = await stateDb.Notifications.Where(x => x.UserId == techId && x.Subject == "Đã lên lịch lắp đặt bổ sung" &&
                x.Message == $"Xem lịch chuyến bổ sung của nhiệm vụ #{jobId}.").Select(x => x.Channel).ToListAsync();
            Assert.Equal(2, channels.Count);
            Assert.Contains(NotificationChannel.WEB, channels);
            Assert.Contains(NotificationChannel.EMAIL, channels);
        }
        Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(stock + "/submit",
            new SaveStockPreparation(await Revision(), [new(lineId, typeId, [code + "-replacement"])], null))).StatusCode);
        var quantities = (await ReadAsync(await tech.PostAsJsonAsync(stock + "/quantities",
            new RequestStockQuantities(await Revision(), [])))).GetProperty("report");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{quantities.GetProperty("id").GetInt32()}/review",
            new ReviewStockPreparation(quantities.GetProperty("version").GetInt32(), true, null, await Revision()))).StatusCode);
        var newPlan = (await Work()).GetProperty("trips")[1].GetProperty("plan");
        clock.FixedUtcNow = newPlan.GetProperty("earliestDepartureAt").GetDateTimeOffset().AddSeconds(1);
        var supplemental = await ReadAsync(await tech.PostAsJsonAsync(stock + "/receive",
            new ConfirmStockPickup(await Revision(), quantities.GetProperty("id").GetInt32(), true)));
        Assert.True(supplemental.GetProperty("supplement").GetBoolean());
        Assert.Equal("Approved", supplemental.GetProperty("report").GetProperty("status").GetString());
        var updated = await Work();
        Assert.Equal("READY_TO_TRAVEL", updated.GetProperty("status").GetString());
        Assert.Equal(BoundaryGeometry.Serialize(actualFarm),
            BoundaryGeometry.Serialize(updated.GetProperty("actualGeometry").GetProperty("farm").GetProperty("boundary").Deserialize<BoundaryPolygon>(json)));
        Assert.Equal(2, updated.GetProperty("trips").GetArrayLength());
        Assert.Equal(code + "-replacement", updated.GetProperty("faults")[0].GetProperty("replacementSerial").GetString());
        Assert.Equal(HttpStatusCode.NoContent, await Action("depart"));
        Assert.Equal(HttpStatusCode.NoContent, await Action("arrive", [image]));
        clock.FixedUtcNow = newPlan.GetProperty("appointmentAt").GetDateTimeOffset().AddSeconds(1);
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-installation"));
        var replacement = updated.GetProperty("devices")[0].GetProperty("serialId").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "channel")], true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(field + $"/devices/{replacement}",
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "channel")], true, null))).StatusCode);
        async Task RecordReading(string key, TimeSpan offset, decimal value = 25m,
            SensorReadingPurpose purpose = SensorReadingPurpose.Operational)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var nodeId = await db.SensorNodes.Where(x => x.DeviceCode == code).Select(x => x.Id).SingleAsync();
            var channelId = await db.Set<SensorChannel>().Where(x => x.SensorNodeId == nodeId).Select(x => x.Id).SingleAsync();
            var now = clock.GetUtcNow();
            var gateway = new Gateway { Code = code + "-" + key, Name = "Gateway test", GatewayType = "STATIONARY", Status = "ONLINE", CreatedAt = now };
            db.Add(new SensorReading { SensorChannelId = channelId, Gateway = gateway, Purpose = purpose,
                InstallationJobId = purpose == SensorReadingPurpose.InstallationTest ? jobId : null, SourceRecordKey = key,
                Value = value, MeasuredAt = now.Add(offset), CollectedAt = now.Add(offset), ReceivedAt = now, IsValid = true });
            await db.SaveChangesAsync();
        }
        await RecordReading("old", TimeSpan.FromHours(-1));
        Assert.False((await Work()).GetProperty("canComplete").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Không có dữ liệu mới", null, null, [image]))).StatusCode);
        await RecordReading("fresh", TimeSpan.Zero, purpose: SensorReadingPurpose.InstallationTest);
        Assert.True((await Work()).GetProperty("canComplete").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Đủ thiết bị", null, null, [image]))).StatusCode);
        var finalReport = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        var reportsQueue = await ReadAsync(await admin.GetAsync("/api/admin/installation-reports?search=" + jobId));
        Assert.Contains(reportsQueue.EnumerateArray(), row => row.GetProperty("id").GetInt32() == sent &&
            row.GetProperty("tripId").ValueKind == JsonValueKind.Number && !row.GetProperty("fieldComplete").GetBoolean());
        Assert.Contains(reportsQueue.EnumerateArray(), row => row.GetProperty("id").GetInt32() == finalReport &&
            row.GetProperty("fieldComplete").GetBoolean() && row.GetProperty("approved").ValueKind == JsonValueKind.Null);
        var reportMeta = await ReadAsync(await admin.GetAsync($"/api/admin/installation-reports/{jobId}/{finalReport}"));
        Assert.Equal(finalReport, reportMeta.GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync($"/api/admin/installation-reports/{jobId}/{finalReport}")).StatusCode);
        var detail = await ReadAsync(await admin.GetAsync(field + "/reports/" + finalReport));
        Assert.Equal(comparedZone.GetProperty("geometryId").GetString(),
            ZoneComparison(detail.GetProperty("actualGeometry")).GetProperty("geometryId").GetString());
        Assert.Equal(25m, detail.GetProperty("devices")[0].GetProperty("readings")[0].GetProperty("value").GetDecimal());
        Assert.Equal(BoundaryGeometry.Serialize(actualFarm),
            BoundaryGeometry.Serialize(detail.GetProperty("farmBoundary").Deserialize<BoundaryPolygon>(json)));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), finalReport, true, null))).StatusCode);
        Assert.Equal("AWAITING_CUSTOMER_ACCEPTANCE", (await Work()).GetProperty("status").GetString());
        var syncedFarm = await ReadAsync(await signingOwner.GetAsync($"/api/farms/{farmKey}"));
        var syncedZone = await ReadAsync(await signingOwner.GetAsync(zonePath));
        Assert.Equal(BoundaryGeometry.Serialize(actualFarm), BoundaryGeometry.Serialize(syncedFarm.GetProperty("boundary").Deserialize<BoundaryPolygon>(json)));
        Assert.Equal(BoundaryGeometry.Serialize(actualZone), BoundaryGeometry.Serialize(syncedZone.GetProperty("boundary").Deserialize<BoundaryPolygon>(json)));
        await using (var syncCheckScope = factory.Services.CreateAsyncScope())
        {
            var syncCheckDb = syncCheckScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var syncedNode = await syncCheckDb.SensorNodes.SingleAsync(x => x.DeviceCode == code);
            Assert.Equal(10m, syncedNode.Latitude);
            Assert.Equal(106m, syncedNode.Longitude);
        }
        Assert.False(await Free());
        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await finalDb.Set<RentalContract>().AnyAsync(x => x.InstallationJobId == jobId));
        if (!customerAcceptance)
        {
            await VerifyGatewayMetadataPreservesStockSetupAsync(finalDb, admin, replacement, code);
            return;
        }

        var owner = signingOwner;
        var outsiderEmail = "b10-other-" + code + "@example.test";
        await ReadAsync(await factory.CreateFixtureUserAsync(admin, new
        {
            email = outsiderEmail, fullName = "Chủ trại khác", password = "Test-password-123!", roles = new[] { "FarmOwner" }
        }));
        using var otherOwner = await LoginAsync(outsiderEmail);
        Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(contract + "/documents/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.PostAsJsonAsync(contract + "/confirm",
            new { version = 1, sha256 = "outsider", agreed = true })).StatusCode);
        var acceptance = "/api/installation-acceptances/" + jobId;
        Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.GetAsync(acceptance)).StatusCode);
        var listing = await ReadAsync(await owner.GetAsync("/api/installation-acceptances"));
        Assert.Contains(listing.EnumerateArray(), item => item.GetProperty("jobId").GetInt32() == jobId);
        var initial = await ReadAsync(await owner.GetAsync(acceptance));
        var initialRound = initial.GetProperty("round");
        await RecordReading("after-approved-report", TimeSpan.FromMinutes(1), 99m, SensorReadingPurpose.InstallationTest);
        var afterLaterTestReading = await ReadAsync(await owner.GetAsync(acceptance));
        Assert.Equal(25m, afterLaterTestReading.GetProperty("devices")[0].GetProperty("latest")[0].GetProperty("value").GetDecimal());
        var initialId = initialRound.GetProperty("id").GetInt32();
        var initialReportRevision = initialRound.GetProperty("reportRevision").GetInt32();
        Assert.Equal(finalReport, initialRound.GetProperty("reportId").GetInt32());
        Assert.True(initial.GetProperty("hasActualGeometry").GetBoolean());
        Assert.Equal(detail.GetProperty("farmBoundary").GetRawText(), initial.GetProperty("farmBoundary").GetRawText());
        Assert.Equal(detail.GetProperty("zones")[0].GetProperty("boundary").GetRawText(), initial.GetProperty("zones")[0].GetProperty("boundary").GetRawText());
        Assert.Equal(BoundaryGeometry.Serialize(actualZone), await finalDb.Zones.Where(x => x.Id == assignedZone).Select(x => x.BoundaryGeoJson).SingleAsync());
        Assert.True(initial.GetProperty("canDecide").GetBoolean());
        Assert.Equal(25m, initial.GetProperty("devices")[0].GetProperty("latest")[0].GetProperty("value").GetDecimal());
        Assert.DoesNotContain("hardwareCode", initial.GetRawText());
        Assert.DoesNotContain("Đủ thiết bị", initial.GetRawText());
        if (beforeCustomerAcceptance is not null)
        {
            var contractId = await finalDb.Set<ElectronicRental>().Where(rental => rental.ProposalId == proposalId)
                .Select(rental => rental.Id).SingleAsync();
            beforeCustomerAcceptance(jobId, contractId);
            return;
        }
        var confirmation = new AcceptanceDecision(initialId, initialReportRevision, true, null);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.PostAsJsonAsync(acceptance + "/decision", confirmation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(acceptance + "/decision", confirmation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync(acceptance + "/decision", confirmation)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(acceptance + "/decision",
            confirmation with { ReportRevision = initialReportRevision - 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(acceptance + "/decision",
            confirmation with { Agree = false, Note = "Serial sai", SerialIds = [serial] })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(acceptance + "/decision",
            confirmation with { Agree = false, Note = "Cần kiểm tra lại số đo", SerialIds = [replacement], Images = [image] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(acceptance + "/decision", confirmation)).StatusCode);
        var complained = await ReadAsync(await admin.GetAsync(acceptance));
        Assert.True(complained.GetProperty("canResolve").GetBoolean());
        Assert.Single(complained.GetProperty("complaintImages").EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(acceptance + "/resolution",
            new AcceptanceResolution(initialId, await Revision(), "Remote", "Ghi chú nội bộ để kiểm tra"))).StatusCode);
        var technicianView = await ReadAsync(await tech.GetAsync(acceptance));
        Assert.Equal("Ghi chú nội bộ để kiểm tra", technicianView.GetProperty("round").GetProperty("resolutionNote").GetString());
        Assert.DoesNotContain("Ghi chú nội bộ để kiểm tra", (await ReadAsync(await owner.GetAsync(acceptance))).GetRawText());
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-return"));
        Assert.Equal(HttpStatusCode.NoContent, await Action("finish-return"));
        var tripHistory = (await Work()).GetProperty("trips").GetRawText();
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Kiểm tra từ xa", null, null, [image]))).StatusCode);
        var revised = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        var review = new FieldDecision(await Revision(), revised, true, null);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review", review)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(field + "/reports/review", review)).StatusCode);
        Assert.Equal(tripHistory, (await Work()).GetProperty("trips").GetRawText());
        var fresh = await ReadAsync(await owner.GetAsync(acceptance));
        var freshRound = fresh.GetProperty("round");
        Assert.Equal(2, fresh.GetProperty("history").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(acceptance + "/decision", confirmation)).StatusCode);
        var current = new AcceptanceDecision(freshRound.GetProperty("id").GetInt32(), freshRound.GetProperty("reportRevision").GetInt32(), true, null);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(acceptance + "/decision",
            current with { Agree = false, OtherIssue = true, Note = "Đề nghị kiểm tra tại trang trại" })).StatusCode);
        using var onsiteResolution = await admin.PostAsJsonAsync(acceptance + "/resolution",
            new AcceptanceResolution(current.RoundId, await Revision(), "OnSite", "Đối chiếu vị trí tại trang trại"));
        Assert.True(onsiteResolution.StatusCode == HttpStatusCode.NoContent,
            $"OnSite resolution expected 204, got {(int)onsiteResolution.StatusCode}: {await onsiteResolution.Content.ReadAsStringAsync()}");
        var beforeOnsite = await Work();
        Assert.Equal("WAITING_SUPPLEMENT", beforeOnsite.GetProperty("status").GetString());
        var returnedAt = beforeOnsite.GetProperty("trips").EnumerateArray().Last().GetProperty("returnedAt").GetDateTimeOffset();
        var scheduleNow = clock.GetUtcNow();
        // The previous trip occupies its entire Vietnam return day, even for this same job.
        var onsiteAppointment = NextFieldAppointment(returnedAt > scheduleNow ? returnedAt : scheduleNow);
        Assert.True(onsiteAppointment.ToOffset(TimeSpan.FromHours(7)).Date > returnedAt.ToOffset(TimeSpan.FromHours(7)).Date);
        await ScheduleTripAsync(trip with { AppointmentAt = onsiteAppointment });
        clock.FixedUtcNow = onsiteAppointment.AddSeconds(-1);
        Assert.Equal(HttpStatusCode.NoContent, await Action("depart"));
        clock.FixedUtcNow = onsiteAppointment;
        Assert.Equal(HttpStatusCode.NoContent, await Action("arrive", [image]));
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-installation"));
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Đã kiểm tra tại trang trại", null, null, [image]))).StatusCode);
        var onsiteReport = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), onsiteReport, true, null))).StatusCode);
        fresh = await ReadAsync(await owner.GetAsync(acceptance));
        Assert.Equal(3, fresh.GetProperty("history").GetArrayLength());
        var newestAdmin = await ReadAsync(await admin.GetAsync("/api/admin/installation-acceptances?status=Open&search=" + jobId));
        var adminRound = Assert.Single(newestAdmin.EnumerateArray(), x => x.GetProperty("jobId").GetInt32() == jobId);
        Assert.Equal(fresh.GetProperty("round").GetProperty("id").GetInt32(), adminRound.GetProperty("id").GetInt32());
        var disputedAdmin = await ReadAsync(await admin.GetAsync("/api/admin/installation-acceptances?status=Disputed&search=" + jobId));
        Assert.DoesNotContain(disputedAdmin.EnumerateArray(), x => x.GetProperty("jobId").GetInt32() == jobId);
        var historical = await ReadAsync(await owner.GetAsync(acceptance + "?roundId=" + initialId));
        Assert.Equal(initialId, historical.GetProperty("round").GetProperty("id").GetInt32());
        Assert.False(historical.GetProperty("canDecide").GetBoolean());
        await finalDb.SensorNodes.Where(x => x.DeviceCode == code).ExecuteUpdateAsync(set => set.SetProperty(x => x.Longitude, 106.05m));
        freshRound = fresh.GetProperty("round");
        current = new AcceptanceDecision(freshRound.GetProperty("id").GetInt32(), freshRound.GetProperty("reportRevision").GetInt32(), true, null);
        if (withTestBasis)
        {
            // Seed synchronized evidence at the activation boundary, after the approved field report exists.
            var setup = await finalDb.Set<InstallationDeviceSetup>().Where(x => x.StockSerial.Report.JobId == jobId && x.ReleasedAt == null)
                .Select(x => new { x.Id, x.ZoneId, x.StockSerial.Device.DeviceCode }).FirstAsync();
            var farm = await finalDb.InstallationJobs.Where(x => x.Id == jobId)
                .Select(x => x.InstallationRequest.FarmId).SingleAsync();
            var techIdForTest = await finalDb.InstallationJobs.Where(x => x.Id == jobId).Select(x => x.TechnicianId).SingleAsync();
            var attempt = new InstallationTestAttempt
            {
                InstallationJobId = jobId, FarmId = farm, TechnicianId = techIdForTest, Number = 1, ExecutionId = Guid.NewGuid(),
                PreparedAt = DateTimeOffset.UtcNow, State = InstallationTestState.Synchronized, SnapshotJson = "{}",
                ResultsJson = JsonSerializer.Serialize(new
                {
                    results = new[] { new InstallationTestSensorResult(new(setup.Id, setup.DeviceCode, setup.ZoneId!.Value, 1, []),
                        InstallationTestSensorStatus.Passed, []) }
                }, json)
            };
            finalDb.Add(attempt);
            await finalDb.SaveChangesAsync();
            var currentReport = await finalDb.InstallationReports.SingleAsync(x => x.Id == onsiteReport);
            var contents = System.Text.Json.Nodes.JsonNode.Parse(currentReport.FieldSnapshotJson!)!.AsObject();
            contents["basisTestId"] = attempt.Id;
            currentReport.FieldSnapshotJson = contents.ToJsonString();
            await finalDb.SaveChangesAsync();
        }
        var competingDecision = conflictingCustomerDecision
            ? current with { Agree = false, Note = "Cần kiểm tra lại thiết bị", OtherIssue = true }
            : current;
        var decisions = await Task.WhenAll(owner.PostAsJsonAsync(acceptance + "/decision", current),
            owner.PostAsJsonAsync(acceptance + "/decision", competingDecision));
        Assert.Single(decisions, x => x.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(decisions, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(acceptance + "/decision", current)).StatusCode);
        var decided = await finalDb.Set<InstallationAcceptance>().SingleAsync(x => x.JobId == jobId && x.Id == current.RoundId);
        var electronicRental = await finalDb.Set<ElectronicRental>().SingleAsync(x => x.ProposalId == proposalId);
        var shouldActivate = decided.Outcome == InstallationAcceptanceOutcome.Accepted && electronicRental.BalanceVnd == 0;
        Assert.Equal(shouldActivate ? 1 : 0,
            await finalDb.Set<RentalContract>().CountAsync(x => x.InstallationJobId == jobId));
        Assert.Equal(1, await finalDb.Set<PayOsTransaction>().CountAsync(x => x.RentalProposalId == proposalId));
        if (shouldActivate)
        {
            Assert.NotNull(electronicRental.ActivatedAt);
            var activatedContractId = electronicRental.RentalContractId!.Value;
            Assert.Equal(1, await finalDb.Set<RentalHistory>().CountAsync(x => x.ContractId == activatedContractId && x.Action == "ACTIVATED"));
        }
        if (withTestBasis)
        {
            Assert.NotNull(electronicRental.ActivatedAt);
            Assert.Empty((await ReadAsync(await owner.GetAsync(contract + "/payments"))).EnumerateArray());
            Assert.Equal(originalPdf, await owner.GetByteArrayAsync(contract + "/documents/1"));
            return;
        }
        if (stopAfterDecisionRace) return;
        if (balanceRecovery is not null)
        {
            await VerifyBalanceRecoveryAsync(balanceRecovery, signingOwner, admin, contract, finalDb, electronicRental,
                finalScope.ServiceProvider.GetRequiredService<ElectronicRentalRepository>(), provider, clock);
            return;
        }
        Assert.Equal("AWAITING_RENTAL_BALANCE", (await Work()).GetProperty("status").GetString());
        Assert.Equal(prepaid ? 1 : 0, await finalDb.Set<RentalContract>().CountAsync(x => x.InstallationJobId == jobId));
        var farmId = fresh.GetProperty("requestId").GetInt32();
        Assert.Equal(prepaid, await finalDb.InstallationRequests.Where(x => x.Id == farmId).Select(x => x.Farm.IsActive).SingleAsync());
        var messagePrefix = $"Nhiệm vụ lắp đặt #{jobId}:";
        Assert.Equal(3, await finalDb.Notifications.CountAsync(x => x.Subject == "Mời nghiệm thu lắp đặt" && x.Message.StartsWith(messagePrefix)));
        if (prepaid)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
            Assert.Empty((await ReadAsync(await signingOwner.GetAsync(contract + "/payments"))).EnumerateArray());
        }
        else
        {
            var checkout = Assert.Single((await ReadAsync(await signingOwner.GetAsync(contract + "/payments"))).EnumerateArray());
            Assert.Equal("PENDING", checkout.GetProperty("status").GetString());
            var staleOrder = checkout.GetProperty("orderCode").GetInt64();
            if (cancellationOutcome is not null)
            {
                var request = new { contactOutcome = cancellationOutcome, reason = "Customer contact outcome recorded" };
                Assert.Equal(HttpStatusCode.Forbidden, (await signingOwner.PostAsJsonAsync(contract + "/cancel", request)).StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(contract + "/cancel", request)).StatusCode);
                var moves = await finalDb.Set<StockMovement>().CountAsync();
                await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == staleOrder)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddHours(11)));
                var adminNoticeId = await finalDb.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
                var deadlines = finalScope.ServiceProvider.GetRequiredService<ElectronicRentalRepository>();
                await deadlines.ProcessDeadlinesAsync(provider, default);
                await deadlines.ProcessDeadlinesAsync(provider, default);
                Assert.Equal(1, await finalDb.Notifications.CountAsync(x => x.UserId == adminNoticeId && x.Subject == "Nhắc thanh toán tiền thuê còn lại" &&
                    x.Message.Contains($"HĐ-{contract.Split('/').Last()}")));
                await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == staleOrder)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
                await deadlines.ProcessDeadlinesAsync(provider, default);
                await deadlines.ProcessDeadlinesAsync(provider, default);
                Assert.Equal("WAITING_BALANCE", (await ReadAsync(await owner.GetAsync(contract))).GetProperty("status").GetString());
                if (cancellationWithNewTerms)
                {
                    // Occupy every candidate for the frozen millisecond with historical, failed deposits.
                    var firstCode = clock.GetUtcNow().ToUnixTimeMilliseconds() * 1000;
                    await finalDb.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO payos_transactions ("OrderCode", "PaymentType", "RentalProposalId", "RentalStockHoldId",
                            "AmountVnd", "CheckoutUrl", "Status", "CreatedAt", "ExpiresAt", "CreatedBy")
                        SELECT code, 'RENTAL_DEPOSIT', {proposalId}, {holdId}, 1000, '', 'FAILED', now(), now(), {adminNoticeId}
                        FROM generate_series({firstCode}, {firstCode + 999}) AS codes(code)
                        ON CONFLICT ("OrderCode") DO NOTHING
                        """);
                    var renewal = await ReadAsync(await admin.PostAsync(contract + "/checkout", null));
                    var renewedOrder = renewal.GetProperty("orderCode").GetInt64();
                    var deadline = renewal.GetProperty("actualLinkExpiresAt").GetDateTimeOffset();
                    Assert.NotEqual(staleOrder, renewedOrder);
                    Assert.NotInRange(renewedOrder, firstCode, firstCode + 999);
                    var noticePrefix = $"HĐ-{contract.Split('/').Last()}";
                    Task<int> Count(string subject) => finalDb.Notifications.CountAsync(x =>
                        x.UserId == adminNoticeId && x.Subject == subject && x.Message.Contains(noticePrefix));
                    const string reminder = "Nhắc thanh toán tiền thuê còn lại";
                    const string expiry = "Link thanh toán tiền thuê đã hết hạn";
                    var reminded = await Count(reminder);
                    var expired = await Count(expiry);
                    var controlled = new ElectronicRentalRepository(finalDb, clock);
                    clock.FixedUtcNow = deadline.AddHours(-12).AddSeconds(-1);
                    await controlled.ProcessDeadlinesAsync(provider, default);
                    Assert.Equal(reminded, await Count(reminder));
                    clock.FixedUtcNow = deadline.AddHours(-12);
                    for (var retry = 0; retry < 2; retry++) await controlled.ProcessDeadlinesAsync(provider, default);
                    Assert.Equal(reminded + 1, await Count(reminder));
                    var cancellations = provider.Cancellations;
                    clock.FixedUtcNow = deadline;
                    for (var retry = 0; retry < 2; retry++) await controlled.ProcessDeadlinesAsync(provider, default);
                    Assert.Equal(cancellations + 1, provider.Cancellations);
                    Assert.Equal(expired + 1, await Count(expiry));
                    Assert.Equal(reminded + 1, await Count(reminder));
                    await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == renewedOrder)
                        .ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
                }
                var cancellation = await ReadAsync(await admin.PostAsJsonAsync(contract + "/cancel", request));
                var repeatedCancellation = await ReadAsync(await admin.PostAsJsonAsync(contract + "/cancel", request));
                Assert.Equal(cancellation.GetProperty("retrievalRequestId").GetInt32(), repeatedCancellation.GetProperty("retrievalRequestId").GetInt32());
                Assert.NotEmpty(cancellation.GetProperty("serials").EnumerateArray());
                // A deposit-only provision cannot establish forfeiture of an additional legacy fee.
                var canForfeit = cancellationWithNewTerms && !legacyCropFlex;
                Assert.Equal(canForfeit, cancellation.GetProperty("forfeitureApplies").GetBoolean());
                Assert.Equal(!canForfeit, cancellation.GetProperty("financialReviewRequired").GetBoolean());
                Assert.Equal(moves, await finalDb.Set<StockMovement>().CountAsync());
                var late = new PayOsVerifiedWebhook(true, "00", staleOrder, 115500, checkout.GetProperty("paymentLinkId").GetString()!,
                    "b942-late", DateTimeOffset.UtcNow.ToString("O"));
                for (var retry = 0; retry < 2; retry++)
                    Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync("/api/payments/payos/webhook", late, new JsonSerializerOptions())).StatusCode);
                Assert.Equal("CANCELLED_AWAITING_RETRIEVAL", (await ReadAsync(await owner.GetAsync(contract))).GetProperty("status").GetString());
                Assert.False(await finalDb.Set<ElectronicRental>().AnyAsync(x => x.ProposalId == proposalId && x.ActivatedAt != null));
                Assert.Equal(115500, await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == staleOrder)
                    .Select(x => x.ProviderAmountVnd).SingleAsync());
                Assert.Equal(originalPdf, await owner.GetByteArrayAsync(contract + "/documents/1"));
                Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(contract + "/activate", null)).StatusCode);
                return;
            }
            await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == staleOrder)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
            Assert.Equal(HttpStatusCode.Forbidden, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
            var unresolved = await ReadAsync(await signingOwner.PostAsync(contract + "/payments/" + staleOrder + "/reconcile", null));
            Assert.Equal("RECONCILIATION_REQUIRED", unresolved.GetProperty("status").GetString());
            await provider.CancelPaymentLinkAsync(staleOrder, default);
            var cancelled = await ReadAsync(await admin.PostAsync($"/api/payments/payos/{staleOrder}/reconcile", null));
            Assert.Equal("FAILED", cancelled.GetProperty("status").GetString());
            checkout = await ReadAsync(await admin.PostAsync(contract + "/checkout", null));
            var repeated = await ReadAsync(await admin.PostAsync(contract + "/checkout", null));
            var order = checkout.GetProperty("orderCode").GetInt64();
            Assert.NotEqual(staleOrder, order);
            Assert.Equal(order, repeated.GetProperty("orderCode").GetInt64());
            Assert.Equal(115500, checkout.GetProperty("amountVnd").GetInt64());
            var createsBeforeReplay = provider.Creates;
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(contract)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(contract + "/payments")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.PostAsync(contract + $"/payments/{order}/reconcile", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await signingOwner.PostAsync(contract + $"/payments/{long.MaxValue}/reconcile", null)).StatusCode);
            var replays = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
                await ReadAsync(await admin.PostAsync(contract + "/checkout", null))));
            Assert.All(replays, replay =>
            {
                Assert.Equal(order, replay.GetProperty("orderCode").GetInt64());
                Assert.Equal(115500, replay.GetProperty("amountVnd").GetInt64());
                Assert.Equal(checkout.GetProperty("paymentLinkId").GetString(), replay.GetProperty("paymentLinkId").GetString());
            });
            Assert.Equal(createsBeforeReplay, provider.Creates);
            var token = await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == order).Select(x => x.PublicStatusToken).SingleAsync();
            Assert.Equal("PENDING", (await ReadAsync(await signingOwner.GetAsync("/api/payments/payos/public/" + token))).GetProperty("status").GetString());
            var issuedSetup = finalDb.Set<InstallationDeviceSetup>().Where(x => x.StockSerial.Report.JobId == jobId && x.ReleasedAt == null);
            await issuedSetup.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.FunctionalCheck, false));
            var payment = new PayOsVerifiedWebhook(true, "00", order, 115500, checkout.GetProperty("paymentLinkId").GetString()!,
                "b11-mock", clock.GetUtcNow().ToString("O"));
            for (var repeat = 0; repeat < 2; repeat++)
                Assert.Equal(HttpStatusCode.OK, (await signingOwner.PostAsJsonAsync("/api/payments/payos/webhook", payment, new JsonSerializerOptions())).StatusCode);
            await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                using var response = await signingOwner.PostAsJsonAsync("/api/payments/payos/webhook", payment, new JsonSerializerOptions());
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }));
            Assert.Equal(createsBeforeReplay, provider.Creates);
            Assert.Equal(1, await finalDb.Set<PayOsTransaction>().CountAsync(x => x.OrderCode == order && x.Status == "SUCCEEDED"));
            Assert.Equal("ACTIVATION_REQUIRED", (await ReadAsync(await signingOwner.GetAsync(contract))).GetProperty("status").GetString());
            Assert.Equal(BoundaryGeometry.Serialize(actualZone), await finalDb.Zones.Where(x => x.Id == assignedZone).Select(x => x.BoundaryGeoJson).SingleAsync());
            Assert.Equal(106.05m, await finalDb.SensorNodes.Where(x => x.DeviceCode == code).Select(x => x.Longitude).SingleAsync());
            Assert.Equal(HttpStatusCode.Forbidden, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
            await issuedSetup.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.FunctionalCheck, true));
            for (var retry = 0; retry < 2; retry++)
                Assert.Equal(HttpStatusCode.NoContent, (await signingOwner.PostAsync(contract + "/activate", null)).StatusCode);
            var list = await admin.GetAsync("/api/payments/payos?paymentType=RENTAL_BALANCE&orderCode=" + order);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Contains("electronicRentalId", await list.Content.ReadAsStringAsync());
        }
        var active = await VerifyActiveContractAsync(signingOwner, contract);
        Assert.Equal(BoundaryGeometry.Serialize(actualFarm), await finalDb.Farms.Where(x => x.Id == farmKey).Select(x => x.BoundaryGeoJson).SingleAsync());
        Assert.Equal(BoundaryGeometry.Serialize(actualZone), await finalDb.Zones.Where(x => x.Id == assignedZone).Select(x => x.BoundaryGeoJson).SingleAsync());
        Assert.Equal(originalPdf, await signingOwner.GetByteArrayAsync(contract + "/documents/1"));
        Assert.Equal(106m, await finalDb.SensorNodes.Where(x => x.DeviceCode == code).Select(x => x.Longitude).SingleAsync());
        Assert.Equal(HttpStatusCode.OK, (await signingOwner.GetAsync($"/api/farms/{farmKey}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(zonePath, new ZoneRequest("Zone đổi", null, null, null, referenceZone))).StatusCode);
        var activation = active.GetProperty("activatedAt").GetDateTimeOffset();
        Assert.Equal(activation.AddDays(7), active.GetProperty("warrantyEndsAt").GetDateTimeOffset());
        Assert.Equal(SensorReadingPurpose.InstallationTest, await finalDb.SensorReadings.Where(x => x.InstallationJobId == jobId && x.SourceRecordKey == "fresh")
            .Select(x => x.Purpose).SingleAsync());
        Assert.Equal(1, await finalDb.Set<RentalContract>().CountAsync(x => x.InstallationJobId == jobId));
        var zoneTerm = await VerifyZoneTermAsync(finalDb, proposalId, activation, prepaid);
        if (expansion)
        {
            using var expansionEngineer = await LoginAsync("engineer@example.com");
            Assert.Equal(HttpStatusCode.NoContent, await Action("start-return"));
            Assert.Equal(HttpStatusCode.NoContent, await Action("finish-return"));
            int? existingUavGatewayId = null, existingSensorGatewayId = null, existingUavGatewaySerialId = null;
            if (registerGatewayDuringExpansion)
            {
                (existingUavGatewayId, existingSensorGatewayId, existingUavGatewaySerialId) =
                    await SeedExpansionGatewaysAsync(finalDb, jobId, assignedZone, code, zoneTerm, techId);
            }
            await VerifyZoneExpansionAsync(finalDb, admin, signingOwner, otherOwner, expansionEngineer, tech, techId, trip,
                farmKey, zoneTerm, code, image, contract, originalPdf, clock, CreateRoutedClient, edge == "zone-late",
                edge is "zone-verification" or "zone-boundary",
                registerGatewayDuringExpansion, existingUavGatewayId, existingSensorGatewayId, existingUavGatewaySerialId,
                verifyChangedBoundary: edge == "zone-boundary");
            return;
        }
        if (!supplement)
        {
            if (prepaid)
            {
                var legacy = System.Text.Json.Nodes.JsonNode.Parse(await finalDb.InstallationReports
                    .Where(x => x.Id == onsiteReport).Select(x => x.FieldSnapshotJson!).SingleAsync())!.AsObject();
                foreach (var member in new[] { "geometryVersion", "farmBoundary", "actualGeometry", "surveyGeometry" }) legacy.Remove(member);
                var serialized = legacy.ToJsonString();
                await finalDb.InstallationReports.Where(x => x.Id == onsiteReport)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.FieldSnapshotJson, serialized));
                var legacyView = await ReadAsync(await owner.GetAsync(acceptance));
                Assert.False(legacyView.GetProperty("hasActualGeometry").GetBoolean());
                Assert.Equal("Accepted", legacyView.GetProperty("round").GetProperty("outcome").GetString());
                Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/farms/{farmKey}")).StatusCode);
            }
            return;
        }
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-return"));
        Assert.Equal(HttpStatusCode.NoContent, await Action("finish-return"));
        await VerifyRentalSupplementAsync(finalDb, admin, signingOwner, otherOwner, tech, techId, trip, zoneTerm, typeId, code, image,
            zeroService, edge, clock, CreateRoutedClient, rentalSupplementGatewayScenario, provider, forceSupplementOrderCollision);
    }

    private static async Task VerifyBalanceRecoveryAsync(string balanceRecovery, HttpClient signingOwner, HttpClient admin,
        string contract, AppDbContext finalDb, ElectronicRental electronicRental, ElectronicRentalRepository deadlines,
        PayOsRentalDepositTests.AdjustedCheckoutProvider provider, TestClock clock)
    {
        var before = await ReadAsync(await signingOwner.GetAsync(contract));
        var attempts = finalDb.Set<PayOsTransaction>().Where(x => x.ElectronicRentalId == electronicRental.Id);
        if (balanceRecovery == "LostResponse")
        {
            var first = await attempts.AsNoTracking().SingleAsync();
            Assert.Equal("RECONCILIATION_REQUIRED", before.GetProperty("paymentStage").GetString());
            await attempts.ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-5)));
            await deadlines.ProcessDeadlinesAsync(provider, default);
            await deadlines.ProcessDeadlinesAsync(provider, default);
            var recovered = await attempts.AsNoTracking().SingleAsync();
            Assert.Equal(first.OrderCode, recovered.OrderCode);
            Assert.Equal("PENDING", recovered.Status);
            Assert.Equal(1, provider.Creates);
        }
        else
        {
            Assert.Equal("LINK_CREATION_FAILED", before.GetProperty("paymentStage").GetString());
            Assert.True((await ReadAsync(await admin.GetAsync(contract))).GetProperty("canCheckout").GetBoolean());
            Assert.Empty(await attempts.AsNoTracking().ToArrayAsync());
            Assert.Equal(0, provider.Creates);
            var adminId = await finalDb.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            var notices = finalDb.Notifications.Where(x => x.UserId == adminId && x.Message.Contains($"HĐ-{electronicRental.Id}"));
            Assert.Equal(1, await notices.CountAsync(x => x.Subject == "Chưa tạo được link thanh toán tiền thuê"));
            clock.FixedUtcNow = DateTimeOffset.UtcNow.AddHours(12);
            var controlled = new ElectronicRentalRepository(finalDb, clock);
            await controlled.ProcessDeadlinesAsync(provider, default);
            await controlled.ProcessDeadlinesAsync(provider, default);
            Assert.Equal(1, await notices.CountAsync(x => x.Subject == "Chưa tạo được link thanh toán tiền thuê"));
            Assert.False(await notices.AnyAsync(x => x.Subject == "Nhắc thanh toán tiền thuê còn lại"));
        }
    }

    private static async Task<JsonElement> VerifyActiveContractAsync(HttpClient signingOwner, string contract)
    {
        var active = await ReadAsync(await signingOwner.GetAsync(contract));
        Assert.Equal("ACTIVE", active.GetProperty("status").GetString());
        var listed = (await ReadAsync(await signingOwner.GetAsync("/api/electronic-rentals")))
            .EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == active.GetProperty("id").GetInt32());
        Assert.Equal("ACTIVE", listed.GetProperty("status").GetString());
        Assert.Equal(active.GetProperty("farmEndsAt").GetDateTimeOffset(), listed.GetProperty("farmEndsAt").GetDateTimeOffset());
        Assert.Equal(active.GetProperty("zonePeriods").GetRawText(), listed.GetProperty("zonePeriods").GetRawText());
        return active;
    }

    private static async Task<ElectronicRentalZone> VerifyZoneTermAsync(AppDbContext finalDb, int proposalId,
        DateTimeOffset activation, bool prepaid)
    {
        var zoneTerm = await finalDb.Set<ElectronicRentalZone>().Include(x => x.Serials)
            .SingleAsync(x => x.Rental.ProposalId == proposalId);
        Assert.Single(zoneTerm.Serials);
        Assert.Equal(activation.ToOffset(TimeSpan.FromHours(7)).AddMonths(prepaid ? 9 : 3), zoneTerm.EndsAt);
        if (prepaid)
        {
            var schedule = await finalDb.MaintenanceSchedules.SingleAsync(x => x.ElectronicRentalZoneId == zoneTerm.Id);
            var due = activation.ToOffset(TimeSpan.FromHours(7)).AddMonths(3).ToUniversalTime();
            Assert.Equal(due.AddDays(-7), schedule.NextDueAt);
            var maintenance = new FarmMonitoring.Infrastructure.Persistence.Repositories.MaintenanceScheduleRepository(finalDb);
            Assert.Equal(1, await maintenance.ProcessDueAsync(schedule.Id, schedule.NextDueAt, default));
            Assert.Equal(0, await maintenance.ProcessDueAsync(schedule.Id, due.AddDays(-7), default));
            Assert.Single(await finalDb.MaintenanceOccurrences.Where(x => x.ScheduleId == schedule.Id && x.JobId == null).ToArrayAsync());
        }
        return zoneTerm;
    }

    private static async Task<(int UavGateway, int SensorGateway, int Serial)> SeedExpansionGatewaysAsync(
        AppDbContext finalDb, int jobId, int assignedZone, string code, ElectronicRentalZone zoneTerm, int techId)
    {
        var oldSensorSetup = await finalDb.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .SingleAsync(x => finalDb.Set<InstallationTrip>().Any(t => t.Id == x.TripId && t.JobId == jobId) &&
                x.ZoneId == assignedZone && x.SensorNodeId != null && x.ReleasedAt == null);
        var existingUavGateway = new Gateway { Code = code + "-farm-uav-gw", Name = "Existing Farm UAV Gateway",
            GatewayType = "UAV_GATEWAY", Status = "READY", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        var existingSensorGateway = new Gateway { Code = code + "-zone-a-sg", Name = "Zone A Sensor Gateway",
            GatewayType = "SENSOR_GATEWAY", Status = "READY", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        finalDb.Gateways.AddRange(existingUavGateway, existingSensorGateway);
        await finalDb.SaveChangesAsync();
        var uavSerialDevice = new InventoryDevice { ProductId = oldSensorSetup.StockSerial.Device.ProductId,
            StockImportId = oldSensorSetup.StockSerial.Device.StockImportId, DeviceCode = code + "-farm-uav-serial", Status = InventoryDeviceStatus.Issued };
        var sensorGatewaySerialDevice = new InventoryDevice { ProductId = oldSensorSetup.StockSerial.Device.ProductId,
            StockImportId = oldSensorSetup.StockSerial.Device.StockImportId, DeviceCode = code + "-zone-a-sg-serial", Status = InventoryDeviceStatus.Issued };
        finalDb.Set<InventoryDevice>().AddRange(uavSerialDevice, sensorGatewaySerialDevice);
        await finalDb.SaveChangesAsync();
        var uavSerial = new InstallationStockSerial { ReportId = oldSensorSetup.StockSerial.ReportId,
            InventoryDeviceId = uavSerialDevice.Id, ProposalLineId = oldSensorSetup.StockSerial.ProposalLineId };
        var sensorGatewaySerial = new InstallationStockSerial { ReportId = oldSensorSetup.StockSerial.ReportId,
            InventoryDeviceId = sensorGatewaySerialDevice.Id, ProposalLineId = oldSensorSetup.StockSerial.ProposalLineId };
        finalDb.Set<InstallationStockSerial>().AddRange(uavSerial, sensorGatewaySerial);
        await finalDb.SaveChangesAsync();
        var uavSetup = new InstallationDeviceSetup { StockSerialId = uavSerial.Id, TripId = oldSensorSetup.TripId,
            ZoneId = assignedZone, GatewayId = existingUavGateway.Id, Latitude = 10, Longitude = 106,
            FunctionalCheck = true, ConfiguredAt = DateTimeOffset.UtcNow };
        var sensorGatewaySetup = new InstallationDeviceSetup { StockSerialId = sensorGatewaySerial.Id,
            TripId = oldSensorSetup.TripId, ZoneId = assignedZone, GatewayId = existingSensorGateway.Id,
            Latitude = 10, Longitude = 106, FunctionalCheck = true, ConfiguredAt = DateTimeOffset.UtcNow };
        finalDb.Set<InstallationDeviceSetup>().AddRange(uavSetup, sensorGatewaySetup);
        await finalDb.SaveChangesAsync();
        finalDb.Set<ElectronicRentalFarmSerial>().Add(new ElectronicRentalFarmSerial
            { ElectronicRentalId = zoneTerm.ElectronicRentalId, SetupId = uavSetup.Id });
        finalDb.Set<RentalInstalledSerial>().Add(new RentalInstalledSerial
            { RentalZoneId = zoneTerm.Id, SetupId = sensorGatewaySetup.Id });
        finalDb.GatewaySensorRegistrations.Add(new GatewaySensorRegistration
        {
            UavGatewayId = existingUavGateway.Id, SensorGatewayId = existingSensorGateway.Id,
            SensorNodeId = oldSensorSetup.SensorNodeId!.Value, RegisteredAt = DateTimeOffset.UtcNow, RegisteredByUserId = techId
        });
        await finalDb.SaveChangesAsync();
        return (existingUavGateway.Id, existingSensorGateway.Id, uavSerial.Id);
    }

    private static async Task VerifyGatewayMetadataPreservesStockSetupAsync(AppDbContext db, HttpClient admin, int stockSerialId, string code)
    {
        var existing = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .SingleAsync(x => x.StockSerialId == stockSerialId && x.ReleasedAt == null);
        var now = DateTimeOffset.UtcNow;
        var product = new InventoryDeviceType { Title = "Gateway hardware" };
        db.Add(product);
        await db.SaveChangesAsync();
        var serial = new InstallationStockSerial
        {
            ReportId = existing.StockSerial.ReportId,
            Device = new InventoryDevice
            {
                DeviceCode = code + "-gateway-serial", ProductId = product.Id, StockImportId = existing.StockSerial.Device.StockImportId,
                ImportDate = DateOnly.FromDateTime(now.UtcDateTime), Status = InventoryDeviceStatus.Issued
            }
        };

        var gatewayCode = code + "-setup-gateway";
        var gateway = await ReadAsync(await admin.PostAsJsonAsync("/api/gateways", new
        {
            code = gatewayCode, name = "Gateway setup", gatewayType = "SENSOR_GATEWAY", hardwareType = "ESP32", status = "OFFLINE"
        }));
        var gatewayId = gateway.GetProperty("id").GetInt32();
        var setup = new InstallationDeviceSetup
        {
            StockSerial = serial, TripId = existing.TripId, ZoneId = existing.ZoneId, GatewayId = gatewayId,
            Latitude = existing.Latitude, Longitude = existing.Longitude, ConfiguredAt = now
        };
        db.Add(setup);
        await db.SaveChangesAsync();

        var updated = await ReadAsync(await admin.PutAsJsonAsync($"/api/gateways/{gatewayId}", new
        {
            code = gatewayCode, name = "Gateway setup", gatewayType = "SENSOR_GATEWAY", hardwareModel = "ESP32 DevKit", status = "OFFLINE"
        }));
        Assert.Equal("ESP32", updated.GetProperty("hardwareType").GetString());
        Assert.Equal("ESP32 DevKit", updated.GetProperty("hardwareModel").GetString());
        var persisted = await db.Set<InstallationDeviceSetup>().AsNoTracking().Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .SingleAsync(x => x.Id == setup.Id);
        Assert.Equal(gatewayId, persisted.GatewayId);
        Assert.Equal(serial.Id, persisted.StockSerialId);
        Assert.Equal(serial.Device.DeviceCode, persisted.StockSerial.Device.DeviceCode);
        Assert.Null(persisted.ReleasedAt);

        // Exercise this migration's guard without traversing newer, unrelated downgrade guards.
        var appliedMigrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var rollbackSql = db.GetService<IMigrator>().GenerateScript(
            "20261207120000_Mf01ReturnVisitScope", "20261207113000_B98RetrievalFlightRevisit",
            MigrationsSqlGenerationOptions.NoTransactions);
        var rollback = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync(rollbackSql));
        Assert.Contains("MF01 return visit and field evidence", rollback.MessageText);
        Assert.Equal(appliedMigrations, (await db.Database.GetAppliedMigrationsAsync()).ToArray());

        // Replay only the legacy Gateway migrations with their original input columns.
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE gateways DROP COLUMN hardware_type, DROP COLUMN hardware_model, DROP COLUMN legacy_gateway_type;
            DELETE FROM "__EFMigrationsHistory"
            WHERE "MigrationId" IN ('20261128121000_PreserveGatewayHardwareTypes', '20261201020200_SeparateGatewayHardwareMetadata');
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE gateways SET gateway_type = {"ESP32"} WHERE id = {gatewayId}");
        await db.Database.MigrateAsync();

        var migrated = await db.Gateways.AsNoTracking().SingleAsync(x => x.Id == gatewayId);
        Assert.Equal("UNCLASSIFIED", migrated.GatewayType);
        Assert.Equal("ESP32", migrated.HardwareType);
        Assert.Equal("ESP32", migrated.LegacyGatewayType);
        var migratedSetup = await db.Set<InstallationDeviceSetup>().AsNoTracking().Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .SingleAsync(x => x.Id == setup.Id);
        Assert.Equal(gatewayId, migratedSetup.GatewayId);
        Assert.Equal(serial.Id, migratedSetup.StockSerialId);
        Assert.Equal(serial.Device.Id, migratedSetup.StockSerial.Device.Id);
        Assert.Equal(serial.Device.DeviceCode, migratedSetup.StockSerial.Device.DeviceCode);
        Assert.Null(migratedSetup.ReleasedAt);
    }

    private async Task VerifyZoneExpansionAsync(AppDbContext db, HttpClient admin, HttpClient owner,
        HttpClient outsider, HttpClient engineer, HttpClient tech, int techId, InstallationTripRequest trip,
        int farmId, ElectronicRentalZone oldZone, string code, EvidenceImageData image, string contractPath,
        byte[] originalPdf, TestClock clock, Func<HttpClient> createDeviceClient, bool late, bool verifying, bool registerExistingGateway = false,
        int? existingUavGatewayId = null, int? existingSensorGatewayId = null, int? existingUavGatewaySerialId = null,
        bool verifyChangedBoundary = false)
    {
        const string root = "/api/zone-expansions";
        var path = root + "/farms/" + farmId;
        var baseline = (await db.Farms.CountAsync(), await db.Zones.CountAsync(), await db.RentalContracts.CountAsync(),
            await db.Set<PayOsTransaction>().CountAsync(), await db.Set<RentalStockHold>().CountAsync());
        var eligibility = await ReadAsync(await owner.GetAsync(path + "/eligibility"));
        Assert.Contains(eligibility.GetProperty("contracts").EnumerateArray(), row => row.GetProperty("id").GetInt32() == oldZone.ElectronicRentalId);
        var request = new FarmMonitoring.Application.Features.Rentals.ZoneExpansionRequest(oldZone.ElectronicRentalId,
            "Zone mới " + code, "Mít", 1, "Nhiệt độ", 0, 15, "0901234567", null);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(path, request with { ContractId = int.MaxValue })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync(path, request with { Days = 0 })).StatusCode);
        var id = (await ReadAsync(await owner.PostAsJsonAsync(path, request))).GetInt32();
        var row = await ReadAsync(await owner.GetAsync(root + "/" + id));
        Assert.True(row.GetProperty("isOwner").GetBoolean());
        Assert.Equal("Survey", row.GetProperty("status").GetString());
        Assert.Contains(row.GetProperty("existingZones").EnumerateArray(), z => z.GetProperty("id").GetInt32() == oldZone.ZoneId);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(root + "/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(root + "/" + id + "/checkout", null)).StatusCode);
        var consultationId = row.GetProperty("consultationId").GetInt32();
        Assert.Equal("Thuê cho Zone mới", await db.Consultations.Where(c => c.Id == consultationId).Select(c => c.ServiceNeed).SingleAsync());
        Assert.Contains((await ReadAsync(await owner.GetAsync(root + "?farmId=" + farmId))).EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == id);
        Assert.Equal(baseline, (await db.Farms.CountAsync(), await db.Zones.CountAsync(), await db.RentalContracts.CountAsync(),
            await db.Set<PayOsTransaction>().CountAsync(), await db.Set<RentalStockHold>().CountAsync()));
        var adminView = await ReadAsync(await admin.GetAsync(root + "/consultations/" + consultationId));
        Assert.False(adminView.GetProperty("isOwner").GetBoolean());
        var lead = "/api/consultations/" + consultationId;
        var reportPath = lead + "/online-report";
        await ConsultationTestAssignment.AssignAsync(admin, engineer, lead);
        var processing = await ReadAsync(await engineer.PutAsJsonAsync(lead + "/channel",
            new { channel = "ONLINE", expectedRevision = 0 }));
        var processingVersion = processing.GetProperty("processingVersion").GetInt32();
        var item = await OnlineConsultationReportTests.ImportTestProduct(admin, verifying ? 2 : 1);
        var newShape = new BoundaryPolygon("Polygon", [[[105.81, 9.81], [105.84, 9.81], [105.84, 9.84], [105.81, 9.84], [105.81, 9.81]]]);
        var wrongShape = new BoundaryPolygon("Polygon", [[[104, 9], [107, 9], [107, 11], [104, 11], [104, 9]]]);
        var zone = new OnlineReportZone(Guid.NewGuid(), request.ZoneName, "Mít", 1, null, null, null, null, "GRID",
            null, null, null, null, null, null, null, "UNVERIFIED", newShape, DeviceRecommendations: [item], RentalMonths: 0);
        var content = OnlineConsultationReportTests.CompleteFixture(new OnlineReportContent("Không sử dụng tên nhập tay",
            "", 1, "ha", "Mít", null, null, null, "CUSTOMER", null, null, null, [zone]));
        using var invalidBoundary = await engineer.PutAsJsonAsync(reportPath + "/draft",
            new SaveOnlineReport(0, content with { Boundary = wrongShape }, processingVersion));
        Assert.Equal(HttpStatusCode.Conflict, invalidBoundary.StatusCode);
        var error = await invalidBoundary.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Không thể chỉnh sửa ranh giới trang trại trong hồ sơ Zone mới.", error.GetProperty("message").GetString());
        var saved = await ReadAsync(await engineer.PutAsJsonAsync(reportPath + "/draft",
            new SaveOnlineReport(0, content, processingVersion)));
        var submitted = await ReadAsync(await engineer.PostAsJsonAsync(reportPath + "/submit",
            new OnlineReportVersion(saved.GetProperty("version").GetInt32(), processingVersion)));
        const string termsPath = "/api/electronic-rentals/terms";
        RentalTermsVersion? legacyTerms = null;
        RentalTermsVersion? priorTerms = null;
        if (late)
        {
            priorTerms = await db.Set<RentalTermsVersion>().AsNoTracking().OrderByDescending(x => x.Id).FirstAsync();
            legacyTerms = new RentalTermsVersion
            {
                Company = priorTerms.Company, Address = priorTerms.Address, TaxId = priorTerms.TaxId,
                Representative = priorTerms.Representative, Contact = priorTerms.Contact,
                AuthorId = priorTerms.AuthorId, CreatedAt = clock.GetUtcNow(),
                Terms = "Thanh toán 70% giá trị thuê thiết bị còn lại sau khi hoàn thành nghiệm thu lắp đặt."
            };
            db.Add(legacyTerms);
            await db.SaveChangesAsync();
        }
        await ReadAsync(await admin.PostAsJsonAsync(reportPath + "/review",
            new ReviewOnlineReport(submitted.GetProperty("version").GetInt32(), true, null)));

        var viewPath = root + "/" + id;
        var estimated = await ReadAsync(await owner.GetAsync(viewPath));
        var estimate = estimated.GetProperty("estimate");
        var proposalId = estimated.GetProperty("proposalId").GetInt32();
        var hold = await db.Set<RentalStockHold>().AsNoTracking().SingleAsync(x => x.DeviceProposalId == proposalId);
        Assert.Equal(RentalStockHoldStatus.Temporary, hold.Status);
        Assert.Equal(TimeSpan.FromHours(48), hold.ExpiresAt - hold.CreatedAt);
        Assert.False(await db.Set<PayOsTransaction>().AnyAsync(x => x.RentalProposalId == proposalId));
        Assert.Equal(JsonValueKind.Null, estimate.GetProperty("snapshot").GetProperty("cropFlex").ValueKind);
        Assert.Equal(estimate.GetProperty("snapshot").GetProperty("term").GetProperty("price").GetProperty("amountVnd").GetInt64(),
            estimate.GetProperty("amountVnd").GetInt64());
        var agree = new { version = estimate.GetProperty("version").GetInt32(), sha256 = estimate.GetProperty("sha256").GetString(), accepted = true };
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(viewPath + "/estimate/decision", agree with { version = -1 })).StatusCode);
        var decisions = await Task.WhenAll(owner.PostAsJsonAsync(viewPath + "/estimate/decision", agree),
            owner.PostAsJsonAsync(viewPath + "/estimate/decision", agree));
        Assert.All(decisions, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        var expansion = await db.Set<RentalZoneExpansion>().AsNoTracking().SingleAsync(x => x.Id == id);
        var installation = await db.InstallationRequests.SingleAsync(x => x.ProposalId == proposalId);
        Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.Id == hold.Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/zones/" + expansion.ZoneId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/zones/" + expansion.ZoneId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/zones/" + oldZone.ZoneId)).StatusCode);
        var gate = await ReadAsync(await admin.GetAsync("/api/electronic-rentals/assignment/" + installation.Id));
        Assert.True(gate.GetProperty("canAssign").GetBoolean());

        var availability = trip with { AppointmentAt = NextFieldAppointment(clock.GetUtcNow()) };
        var job = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-requests/{installation.Id}/jobs",
            new JobAssignmentRequest(techId, availability.AppointmentAt, "Zone mới", Trip: availability)));
        var jobId = job.GetProperty("id").GetInt32();
        var jobPath = "/api/installation-jobs/" + jobId;
        var field = jobPath + "/field-work";
        var stock = jobPath + "/stock-preparation";
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(jobPath + "/assignment-response",
            new JobResponseRequest(1, true, null))).StatusCode);
        async Task<JsonElement> Work() => await ReadAsync(await tech.GetAsync(field));
        async Task<int> Revision() => (await Work()).GetProperty("revision").GetInt32();
        var equipment = await db.Set<InventoryDevice>().AsNoTracking().Where(x => x.ProductId == db.PublicContent
            .Where(p => p.Id == item.PublicContentId).Select(p => p.InventoryDeviceTypeId).Single()).OrderBy(x => x.Id).FirstAsync();
        var lineId = await db.Set<ProposalLine>().Where(x => x.ProposalId == proposalId).Select(x => x.Id).SingleAsync();
        var stockReport = (await ReadAsync(await tech.PostAsJsonAsync(stock + "/submit",
            new SaveStockPreparation(await Revision(), [new(lineId, equipment.ProductId, [equipment.DeviceCode])], null)))).GetProperty("report");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{stockReport.GetProperty("id").GetInt32()}/review",
            new ReviewStockPreparation(stockReport.GetProperty("version").GetInt32(), true, null))).StatusCode);
        var beyondTerm = await tech.PostAsJsonAsync($"/api/mf01/schedules/installation/{jobId}/preview",
            new { expectedRevision = await Revision(), expectedEventId = 0, outcome = "AGREED", appointmentAt = availability.AppointmentAt.AddYears(10) });
        Assert.Equal(HttpStatusCode.Conflict, beyondTerm.StatusCode);
        Assert.Contains("thời hạn", await beyondTerm.Content.ReadAsStringAsync());
        clock.FixedUtcNow = availability.AppointmentAt.ToUniversalTime().AddSeconds(-1);
        foreach (var step in new[] { "depart", "arrive", "start-installation" })
        {
            if (step == "arrive") clock.FixedUtcNow = availability.AppointmentAt.ToUniversalTime();
                Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/trip/" + step,
                    new FieldVersion(await Revision(), step == "arrive" ? [image] : null))).StatusCode);
        }
        var work = await Work();
        var survey = work.GetProperty("surveyGeometry");
        Assert.True(survey.GetProperty("farmReadOnly").GetBoolean());
        Assert.Single(survey.GetProperty("zones").EnumerateArray());
        var newZoneId = expansion.ZoneId!.Value;
        var actualShape = new BoundaryPolygon("Polygon", [[[105.812, 9.812], [105.839, 9.812], [105.839, 9.839], [105.812, 9.839], [105.812, 9.812]]]);
        var geometry = new InstallationGeometryInput(farmId, null, [new(newZoneId, new(actualShape, "MANUAL", true))],
            ScopeDiscrepancies: [new(newZoneId, "Zone measured on site", false)]);
        async Task<HttpResponseMessage> Save(InstallationGeometryInput value) =>
            await tech.PutAsJsonAsync(field + "/reports/draft", new FieldReportInput(await Revision(), true, null, null, null, null, value));
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(geometry with { Farm = new(actualShape, "MANUAL", true) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(geometry with { Zones = [new(oldZone.ZoneId, new(actualShape, "MANUAL", true))] })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(geometry)).StatusCode);
        var expansionGeometry = (await Work()).GetProperty("actualGeometry");
        Assert.Equal("OFFICIAL", expansionGeometry.GetProperty("farm").GetProperty("method").GetString());
        Assert.Equal(JsonValueKind.Null, expansionGeometry.GetProperty("farm").GetProperty("comparison").ValueKind);
        Assert.Equal(newZoneId, expansionGeometry.GetProperty("zones")[0].GetProperty("zoneId").GetInt32());
        var serial = work.GetProperty("devices")[0].GetProperty("serialId").GetInt32();
        if (registerExistingGateway)
        {
            Assert.NotNull(existingUavGatewayId);
            Assert.NotNull(existingSensorGatewayId);
            Assert.NotNull(existingUavGatewaySerialId);
            if (!await db.SensorTypes.AnyAsync(x => x.Code == "soil_moisture"))
            {
                db.Add(new SensorType { Code = "soil_moisture", Name = "Độ ẩm đất", Unit = "%" });
                await db.SaveChangesAsync();
            }

            var newSensorGateway = new Gateway { Code = code + "-zone-b-sg", Name = "New Zone B Sensor Gateway",
                GatewayType = "SENSOR_GATEWAY", Status = "READY", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(newSensorGateway);
            await db.SaveChangesAsync();
            var newGatewayInventory = new InventoryDevice { ProductId = equipment.ProductId, StockImportId = equipment.StockImportId,
                DeviceCode = code + "-zone-b-sg-serial", Status = InventoryDeviceStatus.Issued };
            db.Set<InventoryDevice>().Add(newGatewayInventory);
            await db.SaveChangesAsync();
            var newGatewaySerial = new InstallationStockSerial { ReportId = stockReport.GetProperty("id").GetInt32(),
                InventoryDeviceId = newGatewayInventory.Id, ProposalLineId = lineId };
            db.Set<InstallationStockSerial>().Add(newGatewaySerial);
            await db.SaveChangesAsync();
            var fieldTripId = await db.Set<InstallationTrip>().Where(x => x.JobId == jobId).Select(x => x.Id).SingleAsync();
            var newGatewaySetup = new InstallationDeviceSetup { StockSerialId = newGatewaySerial.Id, TripId = fieldTripId,
                ZoneId = newZoneId, GatewayId = newSensorGateway.Id, Latitude = 9.83m, Longitude = 105.83m,
                FunctionalCheck = true, ConfiguredAt = DateTimeOffset.UtcNow };
            db.Set<InstallationDeviceSetup>().Add(newGatewaySetup);
            await db.SaveChangesAsync();

            var expectedRevision = await Revision();
            var config = new FieldSetup(expectedRevision, "sensor", code + "-zone-b-node", 9.83m, 105.83m,
                [new("soil_moisture", code + "-zone-b-channel")], true, null, existingUavGatewayId, newSensorGateway.Id);
            using (var wrongJobSerial = await tech.PutAsJsonAsync(field + "/devices/" + existingUavGatewaySerialId, config))
                Assert.Equal(HttpStatusCode.Conflict, wrongJobSerial.StatusCode);

            var foreignGateway = new Gateway { Code = code + "-foreign-farm-gw", Name = "Other Farm UAV Gateway",
                GatewayType = "UAV_GATEWAY", Status = "READY", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(foreignGateway);
            await db.SaveChangesAsync();
            using (var foreignFarm = await tech.PutAsJsonAsync(field + "/devices/" + serial,
                config with { UavGatewayId = foreignGateway.Id }))
                Assert.Equal(HttpStatusCode.Conflict, foreignFarm.StatusCode);

            using var registeredSensorSetup = await tech.PutAsJsonAsync(field + "/devices/" + serial, config);
            Assert.True(registeredSensorSetup.StatusCode == HttpStatusCode.NoContent, await registeredSensorSetup.Content.ReadAsStringAsync());
            var registration = await db.GatewaySensorRegistrations.SingleAsync(x => x.UavGatewayId == existingUavGatewayId &&
                x.SensorGatewayId == newSensorGateway.Id);
            Assert.Equal(techId, registration.RegisteredByUserId);
            Assert.Equal(newZoneId, await db.SensorNodes.Where(x => x.Id == registration.SensorNodeId).Select(x => x.ZoneId).SingleAsync());

            var retry = config with { ExpectedRevision = await Revision() };
            using (var repeated = await tech.PutAsJsonAsync(field + "/devices/" + serial, retry))
                Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
            Assert.Equal(1, await db.GatewaySensorRegistrations.CountAsync(x => x.UavGatewayId == existingUavGatewayId &&
                x.SensorGatewayId == newSensorGateway.Id && x.SensorNodeId == registration.SensorNodeId && x.RevokedAt == null));

            await factory.SeedDeviceCredentialAsync(existingUavGatewayId.Value);
            using var device = createDeviceClient();
            var gatewayCode = await db.Gateways.Where(x => x.Id == existingUavGatewayId).Select(x => x.Code).SingleAsync();
            device.DefaultRequestHeaders.Add("X-Gateway-Code", gatewayCode);
            device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
            using var targetsResponse = await device.GetAsync($"/api/device/gateways/{existingUavGatewayId}/collection-targets");
            Assert.Equal(HttpStatusCode.OK, targetsResponse.StatusCode);
            var targets = (await targetsResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").EnumerateArray().ToArray();
            var existingZoneTarget = Assert.Single(targets);
            Assert.Equal(existingSensorGatewayId, existingZoneTarget.GetProperty("sensorGatewayId").GetInt32());
            Assert.DoesNotContain(targets, x => x.GetProperty("sensorGatewayId").GetInt32() == newSensorGateway.Id);
            return;
        }
        if (verifying)
        {
            var verification = (await Work()).GetProperty("verification");
            var checkId = verification.GetProperty("checks").EnumerateArray().Single(x => x.GetProperty("kind").GetString() == "crop")
                .GetProperty("id").GetString()!;
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(field + "/reports/draft",
                new FieldReportInput(await Revision(), false, null, null, null, null,
                    Verification: [new(checkId, "VERIFIED", "Cây phát triển tốt")]))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + $"/devices/{serial}/faults",
                new FieldFault(await Revision(), null, "Thiết bị lỗi", [image]))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports",
                new FieldReportInput(await Revision(), false, null, "Đổi thiết bị", availability.AppointmentAt.AddDays(1), [image]))).StatusCode);
            var partial = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
                new FieldDecision(await Revision(), partial, true, null))).StatusCode);
            foreach (var step in new[] { "start-return", "finish-return" })
                Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/trip/" + step, new FieldVersion(await Revision()))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + $"/devices/{serial}/receive",
                new FieldVersion(await Revision()))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/trip/schedule",
                new FieldSchedule(await Revision(), availability with { AppointmentAt = availability.AppointmentAt.AddDays(1) }))).StatusCode);
            equipment = await db.Set<InventoryDevice>().AsNoTracking().SingleAsync(x => x.ProductId == equipment.ProductId && x.Id != equipment.Id);
            var replacement = (await ReadAsync(await tech.PostAsJsonAsync(stock + "/submit",
                new SaveStockPreparation(await Revision(), [new(lineId, equipment.ProductId, [equipment.DeviceCode])], null)))).GetProperty("report");
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{replacement.GetProperty("id").GetInt32()}/review",
                new ReviewStockPreparation(replacement.GetProperty("version").GetInt32(), true, null))).StatusCode);
            clock.FixedUtcNow = availability.AppointmentAt.AddDays(1).ToUniversalTime().AddSeconds(-1);
            foreach (var step in new[] { "depart", "arrive", "start-installation" })
            {
                if (step == "arrive") clock.FixedUtcNow = availability.AppointmentAt.AddDays(1).ToUniversalTime();
                    Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/trip/" + step,
                        new FieldVersion(await Revision(), step == "arrive" ? [image] : null))).StatusCode);
            }
            serial = await db.Set<InstallationStockSerial>().Where(x => x.Report.JobId == jobId && x.InventoryDeviceId == equipment.Id)
                .Select(x => x.Id).SingleAsync();
            Assert.Contains((await Work()).GetProperty("verification").GetProperty("results").EnumerateArray(),
                x => x.GetProperty("id").GetString() == checkId && x.GetProperty("actual").GetString() == "Cây phát triển tốt");
        }
        if (!await db.SensorTypes.AnyAsync(x => x.Code == "soil_moisture"))
        {
            db.Add(new SensorType { Code = "soil_moisture", Name = "Độ ẩm đất", Unit = "%" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(field + "/devices/" + serial,
            new FieldSetup(await Revision(), "sensor", code, 9.83m, 105.83m, [new("soil_moisture", "b13-channel")], true, null))).StatusCode);
        using var configured = await tech.PutAsJsonAsync(field + "/devices/" + serial,
            new FieldSetup(await Revision(), "sensor", "b13-" + code, 9.83m, 105.83m, [new("soil_moisture", "b13-channel")], true, null));
        Assert.True(configured.StatusCode == HttpStatusCode.NoContent, await configured.Content.ReadAsStringAsync());
        var channel = await db.SensorChannels.AsNoTracking().SingleAsync(x => x.ChannelCode == "b13-channel" && x.SensorNode.ZoneId == newZoneId);
        await db.SensorNodes.Where(x => x.Id == channel.SensorNodeId).ExecuteUpdateAsync(update => update.SetProperty(x => x.Longitude, 105.85m));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/sensor-channels/{channel.Id}/history")).StatusCode);
        var gateway = await db.Gateways.Where(x => x.Code == code + "-fresh").Select(x => x.Id).SingleAsync();
        var now = clock.GetUtcNow();
        db.Add(new SensorReading { SensorChannelId = channel.Id, GatewayId = gateway, Purpose = SensorReadingPurpose.Operational, SourceRecordKey = "fixture-" + code,
            Value = 15, MeasuredAt = now, CollectedAt = now, ReceivedAt = now, IsValid = true });
        await db.SaveChangesAsync();
        var movedBoundary = new BoundaryPolygon("Polygon", [[[105.813, 9.813], [105.82, 9.813], [105.82, 9.82], [105.813, 9.82], [105.813, 9.813]]]);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(geometry with { Zones = [new(newZoneId, new(movedBoundary, "MANUAL", true))] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Lắp xong", null, null, [image]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(geometry)).StatusCode);
        var verify = (await Work()).GetProperty("verification");
        var checks = verify.GetProperty("checks").EnumerateArray().ToArray();
        var zoneChecks = checks.Where(x => x.GetProperty("required").GetBoolean() && x.GetProperty("kind").GetString() != "boundary").ToArray();
        VerificationInput Result(JsonElement check, string outcome, string? actual, string? note = null, string? impact = null) =>
            new(check.GetProperty("id").GetString()!, outcome, actual, note, impact);
        async Task<HttpStatusCode> SaveChecks(params VerificationInput[] results) =>
            (await tech.PutAsJsonAsync(field + "/reports/draft", new FieldReportInput(await Revision(), false, null, null, null, null,
                Verification: results))).StatusCode;
        async Task<HttpStatusCode> Submit() =>
            (await tech.PostAsJsonAsync(field + "/reports", new FieldReportInput(await Revision(), true, "Lắp xong", null, null, [image]))).StatusCode;
        var power = zoneChecks.Single(x => x.GetProperty("kind").GetString() == "power");
        var terrain = zoneChecks.Single(x => x.GetProperty("kind").GetString() == "terrain");
        Assert.All(zoneChecks, x => Assert.Equal(newZoneId, x.GetProperty("zoneId").GetInt32()));
        Assert.Contains(verify.GetProperty("results").EnumerateArray(), x => x.GetProperty("id").GetString()!.EndsWith(":boundary"));
        if (verifying)
        {
            Assert.Equal(HttpStatusCode.Conflict, await Submit());
            Assert.Equal(HttpStatusCode.BadRequest, await SaveChecks(Result(terrain, "UNAVAILABLE", null, null, "NONE")));
            Assert.Equal(HttpStatusCode.BadRequest, await SaveChecks(Result(power, "DIFFERENT", null, null, "OPERATION")));
            Assert.Equal(HttpStatusCode.BadRequest, await SaveChecks(new VerificationInput("farm:conditions", "VERIFIED", "Ngoài phạm vi")));
        }
        var submittedChecks = zoneChecks.Select(check => check.GetProperty("id").GetString() == power.GetProperty("id").GetString()
            ? Result(check, "DIFFERENT", "Không có điện", "Kiểm tra tại tủ điện", verifying && !verifyChangedBoundary ? "OPERATION" : "NONE") with { Images = [image] }
            : check.GetProperty("id").GetString() == terrain.GetProperty("id").GetString()
                ? Result(check, "UNAVAILABLE", null, "Chưa quan sát được", "NONE")
                : Result(check, "VERIFIED", "Khớp tại thực địa")).ToArray();
        Assert.Equal(HttpStatusCode.NoContent, await SaveChecks(submittedChecks));
        var savedVerification = (await Work()).GetProperty("verification");
        Assert.Contains(savedVerification.GetProperty("results").EnumerateArray(), x =>
            x.GetProperty("outcome").GetString() == "DIFFERENT" && x.GetProperty("verifiedBy").GetInt32() == techId &&
            x.GetProperty("verifiedAt").ValueKind == JsonValueKind.String && x.GetProperty("images").GetArrayLength() == 1);
        var reportBefore = (await ReadAsync(await admin.GetAsync(reportPath)))[0];
        if (verifying)
        {
            var approvedPartial = reportBefore.GetProperty("approvedVerification");
            Assert.DoesNotContain(approvedPartial.GetProperty("results").EnumerateArray(),
                x => x.GetProperty("id").GetString() == power.GetProperty("id").GetString());
        }
        else Assert.Equal(JsonValueKind.Null, reportBefore.GetProperty("approvedVerification").ValueKind);
        var publishedBoundary = await db.Zones.Where(z => z.Id == newZoneId).Select(z => z.BoundaryGeoJson).SingleAsync();
        if (verifyChangedBoundary)
        {
            var narrower = new BoundaryPolygon("Polygon", [[[105.822, 9.822], [105.835, 9.822], [105.835, 9.835], [105.822, 9.835], [105.822, 9.822]]]);
            Assert.Equal(HttpStatusCode.NoContent, (await Save(geometry with { Zones = [new(newZoneId, new(narrower, "MANUAL", true))],
                ScopeDiscrepancies = [new(newZoneId, "Boundary adjustment changes the agreed scope.", true)] })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NoContent, await Submit());
        var reportId = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        if (verifying)
        {
            var returnedId = reportId;
            using var blockedReview = await admin.PostAsJsonAsync(field + "/reports/review",
                new FieldDecision(await Revision(), reportId, true, null));
            Assert.Equal(HttpStatusCode.Conflict, blockedReview.StatusCode);
            if (verifyChangedBoundary)
            {
                Assert.Contains("phạm vi thuê", (await blockedReview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
                Assert.Equal(publishedBoundary, await db.Zones.Where(z => z.Id == newZoneId).Select(z => z.BoundaryGeoJson).SingleAsync());
                Assert.Equal(estimate.GetProperty("sha256").GetString(),
                    (await ReadAsync(await owner.GetAsync(viewPath))).GetProperty("estimate").GetProperty("sha256").GetString());
                Assert.Equal(InventoryDeviceStatus.Issued, await db.Set<InventoryDevice>().Where(d => d.Id == equipment.Id).Select(d => d.Status).SingleAsync());
            }
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
                new FieldDecision(await Revision(), reportId, false, "Kiểm tra nguồn điện"))).StatusCode);
            Assert.Equal("REWORK", (await Work()).GetProperty("status").GetString());
            if (verifyChangedBoundary)
                Assert.Equal(HttpStatusCode.NoContent, (await Save(geometry)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, await SaveChecks(Result(power, "DIFFERENT", "Đã bố trí nguồn thay thế", "Kiểm tra lại", "NONE")));
            Assert.Equal(HttpStatusCode.NoContent, await Submit());
            reportId = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
            Assert.NotEqual(returnedId, reportId);
            var previous = await ReadAsync(await admin.GetAsync(field + "/reports/" + returnedId));
            Assert.Contains(previous.GetProperty("verification").GetProperty("results").EnumerateArray(),
                x => x.GetProperty("outcome").GetString() == "DIFFERENT" && x.GetProperty("impact").GetString() == (verifyChangedBoundary ? "SCOPE" : "OPERATION"));
            if (verifyChangedBoundary)
            {
                var boundaryCheck = checks.Single(x => x.GetProperty("kind").GetString() == "boundary" &&
                    x.GetProperty("zoneId").ValueKind == JsonValueKind.Number &&
                    x.GetProperty("zoneId").GetInt32() == newZoneId);
                var boundaryResult = previous.GetProperty("verification").GetProperty("results").EnumerateArray()
                    .Single(x => x.GetProperty("id").GetString() == boundaryCheck.GetProperty("id").GetString());
                Assert.Equal("SCOPE", boundaryResult.GetProperty("impact").GetString());
                Assert.Equal("Boundary adjustment changes the agreed scope.", boundaryResult.GetProperty("note").GetString());
            }
        }
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), reportId, true, null))).StatusCode);
        var acceptance = "/api/installation-acceptances/" + jobId;
        var accepted = await ReadAsync(await owner.GetAsync(acceptance));
        Assert.Equal(id, accepted.GetProperty("zoneExpansionId").GetInt32());
        var reviewed = (await ReadAsync(await admin.GetAsync(reportPath)))[0];
        Assert.Equal(reportId, reviewed.GetProperty("approvedVerification").GetProperty("reportId").GetInt32());
        Assert.Equal(reportBefore.GetProperty("content").GetRawText(), reviewed.GetProperty("content").GetRawText());
        Assert.Single(accepted.GetProperty("zones").EnumerateArray());
        var round = accepted.GetProperty("round");
        Assert.Equal(reportId, round.GetProperty("reportId").GetInt32());
        if (verifying) return;
        int? reconciliationZoneId = null;
        if (registerExistingGateway)
        {
            var sibling = new Zone { FarmId = farmId, Name = "Sibling zone awaiting reconciliation", CreatedAt = clock.GetUtcNow() };
            db.Zones.Add(sibling);
            await db.SaveChangesAsync();
            var term = new ElectronicRentalZone { ElectronicRentalId = oldZone.ElectronicRentalId, ZoneId = sibling.Id,
                SurveyZoneId = oldZone.SurveyZoneId, StartsAt = clock.GetUtcNow().AddDays(-30),
                EndsAt = clock.GetUtcNow().AddHours(-1), Months = 1 };
            var ownerId = await db.Set<ElectronicRental>().Where(r => r.Id == oldZone.ElectronicRentalId)
                .Select(r => r.RentalContract!.OwnerId).SingleAsync();
            db.Add(new RentalRenewal { ElectronicRentalId = oldZone.ElectronicRentalId, RentalZone = term, OwnerId = ownerId,
                CreatedById = techId, CreatedAt = clock.GetUtcNow(), OldEndsAt = term.EndsAt,
                Status = RentalRenewalStatus.PaymentReconciliation, Assisted = true, Days = 5, AmountVnd = 99_000, QuoteJson = "{}" });
            await db.SaveChangesAsync();
            reconciliationZoneId = sibling.Id;
        }
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(acceptance + "/decision", new AcceptanceDecision(
            round.GetProperty("id").GetInt32(), round.GetProperty("reportRevision").GetInt32(), true, null))).StatusCode);
        Assert.Equal("FinalQuote", (await ReadAsync(await owner.GetAsync(viewPath))).GetProperty("status").GetString());
        Assert.False(await db.Set<PayOsTransaction>().AnyAsync(x => db.Set<RentalZoneExpansionQuote>()
            .Any(q => q.Id == x.ZoneExpansionQuoteId && q.ExpansionId == id)));

        if (late)
        {
            var vietnam = TimeSpan.FromHours(7);
            clock.FixedUtcNow = new DateTimeOffset(now.ToOffset(vietnam).Date.AddDays(1).AddHours(23).AddMinutes(58), vietnam).ToUniversalTime();
        }
        int? approvedTermsId = null;
        if (legacyTerms is not null && priorTerms is not null)
        {
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(viewPath + "/final-quote", null)).StatusCode);
            approvedTermsId = (await ReadAsync(await RentalTemplateFixture.SubmitAsync(admin, new
            {
                priorTerms.Company, priorTerms.Address, priorTerms.TaxId, priorTerms.Representative, priorTerms.Contact,
                priorTerms.Terms, expectedVersion = legacyTerms.Id
            }))).GetProperty("termsVersionId").GetInt32();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync(viewPath + "/final-quote", null)).StatusCode);
        var final = (await ReadAsync(await owner.GetAsync(viewPath))).GetProperty("final");
        Assert.False(final.GetProperty("termsReviewRequired").GetBoolean());
        if (approvedTermsId is int cleanId)
        {
            var savedFinal = await db.Set<RentalZoneExpansionQuote>().AsNoTracking()
                .SingleAsync(q => q.ExpansionId == id && q.Kind == ZoneExpansionQuoteKind.Final);
            Assert.Equal(cleanId, savedFinal.TermsVersionId);
            Assert.Equal(legacyTerms!.Terms, (await ReadAsync(await admin.GetAsync(termsPath + "/" + legacyTerms.Id)))
                .GetProperty("terms").GetString());
        }
        var finalVersion = final.GetProperty("version").GetInt32();
        var finalAmount = final.GetProperty("amountVnd").GetInt64();
        var pdfPath = viewPath + "/appendices/" + finalVersion;
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(pdfPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(viewPath + "/final-quote/decision",
            new { version = finalVersion, sha256 = final.GetProperty("sha256").GetString(), accepted = true })).StatusCode);
        var order = (await ReadAsync(await owner.PostAsync(viewPath + "/checkout", null))).GetProperty("orderCode").GetString()!;
        var duplicate = (await ReadAsync(await owner.PostAsync(viewPath + "/checkout", null))).GetProperty("orderCode").GetString();
        Assert.Equal(order, duplicate);
        var orderNumber = long.Parse(order, System.Globalization.CultureInfo.InvariantCulture);
        var attempt = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.OrderCode == orderNumber);
        Assert.Equal("ZONE_EXPANSION_RENT", attempt.PaymentType);
        var list = await admin.GetAsync("/api/payments/payos?paymentType=ZONE_EXPANSION_RENT&orderCode=" + order);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("\"zoneExpansionId\":" + id, await list.Content.ReadAsStringAsync());
        var paidAt = clock.GetUtcNow();
        if (late) clock.FixedUtcNow = paidAt.AddMinutes(4);
        var callback = new PayOsVerifiedWebhook(true, "00", orderNumber, finalAmount, attempt.PaymentLinkId!, "fixture-b13", paidAt.ToString("O"));
        if (!late)
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE rental_zone_expansion_quotes ADD CONSTRAINT b13_fixture_force_rollback CHECK ("PublishedAt" IS NULL) NOT VALID
                """);
        try
        {
            for (var count = 0; count < 2; count++)
                Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync("/api/payments/payos/webhook", callback, new JsonSerializerOptions())).StatusCode);
            if (!late)
            {
                Assert.Equal("Paid", (await ReadAsync(await owner.GetAsync(viewPath))).GetProperty("status").GetString());
                Assert.False(await db.Set<ElectronicRentalZone>().AnyAsync(x => x.ZoneId == newZoneId));
                Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(pdfPath)).StatusCode);
            }
        }
        finally
        {
            if (!late) await db.Database.ExecuteSqlRawAsync("ALTER TABLE rental_zone_expansion_quotes DROP CONSTRAINT b13_fixture_force_rollback");
        }
        if (!late)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(viewPath + "/retry-activation", null)).StatusCode);
            for (var count = 0; count < 2; count++)
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(viewPath + "/retry-activation", null)).StatusCode);
        }

        var paid = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.OrderCode == orderNumber);
        Assert.Equal("SUCCEEDED", paid.Status);
        Assert.Equal(finalAmount, paid.ProviderAmountVnd);
        Assert.Equal(originalPdf, await owner.GetByteArrayAsync(contractPath + "/documents/1"));
        Assert.Equal(1, await db.Set<PayOsTransaction>().CountAsync(x => x.ZoneExpansionQuoteId == paid.ZoneExpansionQuoteId));
        var updated = await ReadAsync(await owner.GetAsync(viewPath));
        if (late)
        {
            Assert.Equal("Exception", updated.GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(pdfPath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/zones/" + newZoneId)).StatusCode);
        }
        else
        {
            Assert.Equal("Activated", updated.GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/zones/" + newZoneId)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/sensor-channels/{channel.Id}/history")).StatusCode);
            Assert.Equal(105.83m, await db.SensorNodes.Where(x => x.Id == channel.SensorNodeId).Select(x => x.Longitude).SingleAsync());
            var pdf = await owner.GetByteArrayAsync(pdfPath);
            Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdf)),
                await db.Set<RentalZoneExpansionQuote>().Where(x => x.Id == paid.ZoneExpansionQuoteId).Select(x => x.AppendixSha256).SingleAsync());
            Assert.Equal(1, await db.Set<ElectronicRentalZone>().CountAsync(x => x.ElectronicRentalId == oldZone.ElectronicRentalId && x.ZoneId == newZoneId));
            Assert.Equal(BoundaryGeometry.Serialize(actualShape), await db.Zones.Where(x => x.Id == newZoneId).Select(x => x.BoundaryGeoJson).SingleAsync());
            if (reconciliationZoneId is int siblingId)
            {
                var retrieval = await ReadAsync(await admin.GetAsync($"/api/rental-retrievals/rentals/{oldZone.ElectronicRentalId}"));
                var sibling = Assert.Single(retrieval.GetProperty("zones").EnumerateArray(), z => z.GetProperty("zoneId").GetInt32() == siblingId);
                Assert.Equal("PaymentReconciliation", sibling.GetProperty("renewalStatus").GetString());
                Assert.False(sibling.GetProperty("eligible").GetBoolean());
                var setupId = await db.Set<InstallationDeviceSetup>().Where(s => s.StockSerialId == existingUavGatewaySerialId)
                    .Select(s => s.Id).SingleAsync();
                Assert.Contains(retrieval.GetProperty("protected").EnumerateArray(), item => item.GetProperty("setupId").GetInt32() == setupId);
                Assert.DoesNotContain(retrieval.GetProperty("eligible").EnumerateArray(), item => item.GetProperty("setupId").GetInt32() == setupId);
                Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/zones/" + oldZone.ZoneId)).StatusCode);
            }
        }
        Assert.Equal(InventoryDeviceStatus.Issued, await db.Set<InventoryDevice>().Where(x => x.Id == equipment.Id).Select(x => x.Status).SingleAsync());

        await db.Set<RentalContract>().Where(c => c.Id == db.Set<ElectronicRental>()
                .Where(x => x.Id == oldZone.ElectronicRentalId).Select(x => x.RentalContractId).Single())
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.StartAt, DateTimeOffset.UtcNow.AddDays(-2))
                .SetProperty(c => c.EndAt, DateTimeOffset.UtcNow.AddHours(-1)));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(path, request)).StatusCode);
    }

    private sealed record ExistingSupplementGatewayFixture(int UavId, int UavGatewayId, int UavSerialId, int SensorGatewayId,
        int SensorNodeId, string SensorNodeCode, int SensorGatewaySerialId, string UavGatewayCode, string SensorGatewayCode);

    private static async Task<ExistingSupplementGatewayFixture> SeedExistingSupplementGatewayAsync(AppDbContext db,
        ElectronicRentalZone zone, int actorId, string code)
    {
        var oldSensorSetup = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .Where(x => x.ZoneId == zone.ZoneId && x.SensorNodeId != null && x.ReleasedAt == null &&
                x.StockSerial.Report.Status == InstallationStockReportStatus.Approved && x.StockSerial.ReleasedAt == null &&
                x.StockSerial.Device.Status == InventoryDeviceStatus.Issued)
            .OrderBy(x => x.Id).FirstAsync();
        var oldNodeId = oldSensorSetup.SensorNodeId!.Value;
        var now = DateTimeOffset.UtcNow;
        var uavCode = code + "-existing-uav";
        var sensorCode = code + "-existing-sg";
        var uav = new Gateway { Code = uavCode, Name = "Farm UAV Gateway", GatewayType = "UAV_GATEWAY", Status = "READY",
            IsActive = true, CreatedAt = now };
        var sensor = new Gateway { Code = sensorCode, Name = "Existing Zone Sensor Gateway", GatewayType = "SENSOR_GATEWAY",
            Status = "READY", IsActive = true, CreatedAt = now };
        var aircraft = new Uav { Code = code + "-existing-uav-aircraft", Name = "Farm UAV", Status = "READY",
            IsActive = true, CreatedAt = now };
        uav.Uav = aircraft;
        db.Gateways.AddRange(uav, sensor);
        db.Uavs.Add(aircraft);
        await db.SaveChangesAsync();
        var uavDevice = new InventoryDevice { ProductId = oldSensorSetup.StockSerial.Device.ProductId,
            StockImportId = oldSensorSetup.StockSerial.Device.StockImportId, DeviceCode = code + "-existing-uav-serial",
            Status = InventoryDeviceStatus.Issued };
        var sensorDevice = new InventoryDevice { ProductId = oldSensorSetup.StockSerial.Device.ProductId,
            StockImportId = oldSensorSetup.StockSerial.Device.StockImportId, DeviceCode = code + "-existing-sg-serial",
            Status = InventoryDeviceStatus.Issued };
        var aircraftDevice = new InventoryDevice { ProductId = oldSensorSetup.StockSerial.Device.ProductId,
            StockImportId = oldSensorSetup.StockSerial.Device.StockImportId, DeviceCode = code + "-existing-uav-aircraft-serial",
            Status = InventoryDeviceStatus.Issued };
        db.Set<InventoryDevice>().AddRange(uavDevice, sensorDevice, aircraftDevice);
        await db.SaveChangesAsync();
        var uavSerial = new InstallationStockSerial { ReportId = oldSensorSetup.StockSerial.ReportId,
            InventoryDeviceId = uavDevice.Id, ProposalLineId = oldSensorSetup.StockSerial.ProposalLineId };
        var sensorSerial = new InstallationStockSerial { ReportId = oldSensorSetup.StockSerial.ReportId,
            InventoryDeviceId = sensorDevice.Id, ProposalLineId = oldSensorSetup.StockSerial.ProposalLineId };
        var aircraftSerial = new InstallationStockSerial { ReportId = oldSensorSetup.StockSerial.ReportId,
            InventoryDeviceId = aircraftDevice.Id, ProposalLineId = oldSensorSetup.StockSerial.ProposalLineId };
        db.Set<InstallationStockSerial>().AddRange(uavSerial, sensorSerial, aircraftSerial);
        await db.SaveChangesAsync();
        var uavSetup = new InstallationDeviceSetup { StockSerialId = uavSerial.Id, TripId = oldSensorSetup.TripId,
            ZoneId = zone.ZoneId, GatewayId = uav.Id, Latitude = oldSensorSetup.Latitude, Longitude = oldSensorSetup.Longitude,
            FunctionalCheck = true, ConfiguredAt = now };
        var sensorSetup = new InstallationDeviceSetup { StockSerialId = sensorSerial.Id, TripId = oldSensorSetup.TripId,
            ZoneId = zone.ZoneId, GatewayId = sensor.Id, Latitude = oldSensorSetup.Latitude, Longitude = oldSensorSetup.Longitude,
            FunctionalCheck = true, ConfiguredAt = now };
        var aircraftSetup = new InstallationDeviceSetup { StockSerialId = aircraftSerial.Id, TripId = oldSensorSetup.TripId,
            ZoneId = zone.ZoneId, UavId = aircraft.Id, Latitude = oldSensorSetup.Latitude, Longitude = oldSensorSetup.Longitude,
            FunctionalCheck = true, ConfiguredAt = now };
        db.Set<InstallationDeviceSetup>().AddRange(uavSetup, sensorSetup, aircraftSetup);
        await db.SaveChangesAsync();
        db.Set<ElectronicRentalFarmSerial>().Add(new ElectronicRentalFarmSerial { ElectronicRentalId = zone.ElectronicRentalId,
            SetupId = uavSetup.Id });
        db.Set<ElectronicRentalFarmSerial>().Add(new ElectronicRentalFarmSerial { ElectronicRentalId = zone.ElectronicRentalId,
            SetupId = aircraftSetup.Id });
        db.Set<RentalInstalledSerial>().Add(new RentalInstalledSerial { RentalZoneId = zone.Id, SetupId = sensorSetup.Id });
        db.GatewaySensorRegistrations.Add(new GatewaySensorRegistration { UavGatewayId = uav.Id, SensorGatewayId = sensor.Id,
            SensorNodeId = oldNodeId, RegisteredAt = now, RegisteredByUserId = actorId });
        await db.SaveChangesAsync();
        var oldNodeCode = await db.SensorNodes.Where(x => x.Id == oldNodeId).Select(x => x.DeviceCode).SingleAsync();
        return new(aircraft.Id, uav.Id, uavSerial.Id, sensor.Id, oldNodeId, oldNodeCode, sensorSerial.Id, uavCode, sensorCode);
    }

    private async Task VerifyRentalSupplementAsync(AppDbContext db, HttpClient admin, HttpClient owner, HttpClient outsider,
        HttpClient tech, int techId, InstallationTripRequest trip, ElectronicRentalZone zone,
        int typeId, string code, EvidenceImageData image, bool zeroService, string? edge, TestClock clock,
        Func<HttpClient> createDeviceClient, int gatewayScenario, PayOsRentalDepositTests.AdjustedCheckoutProvider provider,
        bool forceOrderCollision = false)
    {
        const string root = "/api/rental-supplements";
        var existingGateways = gatewayScenario == 0 ? null : await SeedExistingSupplementGatewayAsync(db, zone, techId, code);
        var product = await db.PublicContent.SingleAsync(x => x.InventoryDeviceTypeId == typeId);
        product.Published = true; product.AllowRental = true; product.Available = true;
        product.EstimatedMonthlyRentVnd = 30000; product.MeasurementsJson = JsonSerializer.Serialize(new[] { code });
        InventoryDeviceType? sensorGatewayType = null;
        PublicContent? sensorGatewayProduct = null;
        InventoryDevice? sensorGatewayDevice = null;
        if (gatewayScenario == 2)
        {
            sensorGatewayType = new InventoryDeviceType { Title = "Supplement Sensor Gateway" };
            db.Set<InventoryDeviceType>().Add(sensorGatewayType);
            await db.SaveChangesAsync();
            sensorGatewayProduct = new PublicContent { Kind = PublicContentKind.DEVICE, Title = "Sensor Gateway bổ sung",
                InventoryDeviceTypeId = sensorGatewayType.Id, Published = true, AllowRental = true, Available = true,
                EstimatedMonthlyRentVnd = 45000, MeasurementsJson = "[]" };
            db.Add(sensorGatewayProduct);
        }
        var import = new StockImport { ActorId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync(),
            CreatedAt = DateTimeOffset.UtcNow };
        var device = new InventoryDevice { ProductId = typeId, DeviceCode = code + "-b12", Status = InventoryDeviceStatus.Available };
        import.Devices.Add(device);
        if (sensorGatewayType is not null)
        {
            sensorGatewayDevice = new InventoryDevice { ProductId = sensorGatewayType.Id, DeviceCode = code + "-b12-sg002",
                Status = InventoryDeviceStatus.Available };
            import.Devices.Add(sensorGatewayDevice);
        }
        db.Add(import);
        await db.SaveChangesAsync();
        var originalCounts = (await db.Farms.CountAsync(), await db.Zones.CountAsync(), await db.RentalContracts.CountAsync());
        var lines = new List<object> { new { productId = product.Id, quantity = 1 } };
        if (sensorGatewayProduct is not null) lines.Add(new { productId = sensorGatewayProduct.Id, quantity = 1 });
        var input = new { zoneId = zone.ZoneId, revision = 0, lines };
        Assert.Equal(HttpStatusCode.Conflict, (await outsider.PostAsJsonAsync(root, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(root, new
        {
            input.zoneId, input.revision, lines = new[] { new { productId = product.Id, quantity = 99 } }
        })).StatusCode);
        var id = (await ReadAsync(await owner.PostAsJsonAsync(root, input))).GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(root, input)).StatusCode);
        var path = root + "/" + id;
        TechnicalFeePolicyVersion? zeroPolicy = null;
        if (zeroService)
        {
            var policyId = await db.Set<TechnicalFeePolicyVersion>().MaxAsync(x => x.Id) + 1;
            zeroPolicy = new TechnicalFeePolicyVersion { Id = policyId, VersionCode = $"TECH-{policyId}",
                CreatedAt = DateTimeOffset.UtcNow, EffectiveAt = DateTimeOffset.UtcNow, ChangeReason = "B12 zero fee fixture" };
            db.Add(zeroPolicy);
            await db.SaveChangesAsync();
        }
        var quoteInput = new { revision = 1, officeCode = trip.OfficeCode, estimatedCompletion = DateTimeOffset.UtcNow.AddDays(6),
            configurationRequired = !zeroService, adjustedDistanceKm = zeroService ? 0.001m : (decimal?)null,
            adjustmentReason = zeroService ? "Khoảng cách thử nghiệm" : null };
        using var quoted = await admin.PostAsJsonAsync(path + "/quotes", quoteInput);
        if (zeroPolicy is not null) { db.Remove(zeroPolicy); await db.SaveChangesAsync(); }
        Assert.True(quoted.StatusCode == HttpStatusCode.NoContent, await quoted.Content.ReadAsStringAsync());
        async Task<JsonElement> View() => await ReadAsync(await owner.GetAsync(path));
        var row = await View();
        var quote = row.GetProperty("quotes")[0];
        Assert.Equal(JsonValueKind.Null, row.GetProperty("installationRequestId").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path + "/documents/1")).StatusCode);
        if (edge is "decline-no-order" or "decline-open" or "decline-paid" or "decline-unknown")
        {
            long? order = null;
            if (edge != "decline-no-order")
            {
                Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(path + "/confirm",
                    new { version = 1, sha256 = quote.GetProperty("sha256").GetString(), accepted = true })).StatusCode);
                var checkout = await ReadAsync(await owner.PostAsync(path + "/checkout", null));
                order = checkout.GetProperty("orderCode").GetInt64();
                if (edge is "decline-paid" or "decline-unknown")
                    provider.Observe(order.Value, edge == "decline-paid" ? "Paid" : "Unknown", clock.GetUtcNow());
                row = await View();
            }
            var cancellationCount = provider.Cancellations;
            var decline = new { revision = row.GetProperty("revision").GetInt32(), version = 1,
                sha256 = quote.GetProperty("sha256").GetString(), reason = "No further equipment needed." };
            Assert.False((await outsider.PostAsJsonAsync(path + "/decline", decline)).IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(path + "/decline", decline with { revision = 0 })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(path + "/decline", decline)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(path + "/decline", decline)).StatusCode);
            var resolved = await View();
            var safeToRelease = edge is "decline-no-order" or "decline-open";
            Assert.Equal(safeToRelease ? "Cancelled" : "Exception", resolved.GetProperty("status").GetString());
            Assert.Equal(decline.reason, resolved.GetProperty("quotes")[0].GetProperty("declineReason").GetString());
            Assert.Equal(cancellationCount + (edge == "decline-open" ? 1 : 0), provider.Cancellations);
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(path + "/checkout", null)).StatusCode);
            Assert.False(await db.InstallationRequests.AnyAsync(r => r.RentalSupplementId == id));
            var hold = await db.Set<RentalStockHold>().AsNoTracking().SingleAsync(h => h.RentalSupplementId == id);
            Assert.Equal(safeToRelease ? RentalStockHoldStatus.Released : RentalStockHoldStatus.Temporary, hold.Status);
            Assert.Equal(safeToRelease, hold.ReleasedAt.HasValue);
            if (order.HasValue)
            {
                var payment = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(p => p.OrderCode == order);
                Assert.Equal(edge == "decline-paid", payment.PaidAt.HasValue);
            }
            using var newRequest = await owner.PostAsJsonAsync(root, input);
            Assert.Equal(safeToRelease ? HttpStatusCode.OK : HttpStatusCode.Conflict, newRequest.StatusCode);
            return;
        }
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(path + "/confirm",
            new { version = 1, sha256 = quote.GetProperty("sha256").GetString(), accepted = true })).StatusCode);
        async Task Pay(string action, long expected, Action? beforeWebhook = null)
        {
            var firstCode = clock.GetUtcNow().ToUnixTimeMilliseconds() * 1000;
            if (forceOrderCollision)
            {
                var actor = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO payos_transactions ("OrderCode", "PaymentType", "ElectronicRentalId", "AmountVnd",
                        "CheckoutUrl", "Status", "CreatedAt", "ExpiresAt", "CreatedBy")
                    SELECT code, 'RENTAL_BALANCE', {zone.ElectronicRentalId}, 1000, '', 'FAILED', now(), now(), {actor}
                    FROM generate_series({firstCode}, {firstCode + 999}) AS codes(code)
                    ON CONFLICT ("OrderCode") DO NOTHING
                    """);
            }
            var createsBefore = provider.Creates;
            var info = await ReadAsync(await owner.PostAsync(path + action, null));
            Assert.Equal(expected, info.GetProperty("amountVnd").GetInt64());
            if (forceOrderCollision)
            {
                var order = info.GetProperty("orderCode").GetInt64();
                Assert.NotInRange(order, firstCode, firstCode + 999);
                Assert.Equal(createsBefore + 1, provider.Creates);
                var repeated = await ReadAsync(await owner.PostAsync(path + action, null));
                Assert.Equal(order, repeated.GetProperty("orderCode").GetInt64());
                Assert.Equal(info.GetProperty("paymentLinkId").GetString(), repeated.GetProperty("paymentLinkId").GetString());
                Assert.Equal(createsBefore + 1, provider.Creates);
                Assert.Equal(1, await db.Set<PayOsTransaction>().CountAsync(x => x.OrderCode == order));
            }
            beforeWebhook?.Invoke();
            var payment = new PayOsVerifiedWebhook(true, "00", info.GetProperty("orderCode").GetInt64(), expected,
                info.GetProperty("paymentLinkId").GetString()!, "fixture-b12", clock.GetUtcNow().ToString("O"));
            for (var i = 0; i < 2; i++)
                Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync("/api/payments/payos/webhook", payment, new JsonSerializerOptions())).StatusCode);
        }
        var serviceAmount = quote.GetProperty("price").GetProperty("serviceVnd").GetInt64();
        Assert.Equal(zeroService, serviceAmount == 0);
        if (serviceAmount > 0) await Pay("/checkout", serviceAmount);
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(path + "/checkout", null)).StatusCode);
            Assert.Empty((await ReadAsync(await owner.GetAsync(path + "/payments"))).EnumerateArray());
        }
        row = await View();
        Assert.Equal("ReadyForInstallation", row.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path + "/documents/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(path + "/rent-checkout", null)).StatusCode);
        var installationId = row.GetProperty("installationRequestId").GetInt32();
        var plan = trip with { AppointmentAt = DateTimeOffset.UtcNow.AddDays(10) };
        var job = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-requests/{installationId}/jobs",
            new JobAssignmentRequest(techId, plan.AppointmentAt, "Thuê bổ sung", Trip: plan)));
        var jobId = job.GetProperty("id").GetInt32();
        var jobPath = $"/api/installation-jobs/{jobId}";
        var field = jobPath + "/field-work";
        var stock = jobPath + "/stock-preparation";
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(jobPath + "/assignment-response", new JobResponseRequest(1, true, null))).StatusCode);
        async Task<JsonElement> Work() => await ReadAsync(await tech.GetAsync(field));
        async Task<int> Revision() => (await Work()).GetProperty("revision").GetInt32();
        var stockRequirements = (await ReadAsync(await tech.GetAsync(stock))).GetProperty("requirements").EnumerateArray().ToArray();
        var stockEntries = stockRequirements.Select(x =>
        {
            var requiredType = x.GetProperty("typeId").GetInt32();
            var serialCode = requiredType == typeId ? device.DeviceCode : sensorGatewayDevice!.DeviceCode;
            return new StockPreparationEntry(x.GetProperty("lineId").GetInt32(), requiredType, [serialCode]);
        }).ToArray();
        var report = (await ReadAsync(await tech.PostAsJsonAsync(stock + "/submit",
            new SaveStockPreparation(await Revision(), stockEntries, null)))).GetProperty("report");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{report.GetProperty("id").GetInt32()}/review",
            new ReviewStockPreparation(report.GetProperty("version").GetInt32(), true, null))).StatusCode);
        var beyondTerm = await tech.PostAsJsonAsync($"/api/mf01/schedules/installation/{jobId}/preview",
            new { expectedRevision = await Revision(), expectedEventId = 0, outcome = "AGREED", appointmentAt = plan.AppointmentAt.AddYears(10) });
        Assert.Equal(HttpStatusCode.Conflict, beyondTerm.StatusCode);
        Assert.Contains("thời hạn", await beyondTerm.Content.ReadAsStringAsync());
        clock.FixedUtcNow = plan.AppointmentAt.ToUniversalTime().AddSeconds(-1);
        foreach (var step in new[] { "depart", "arrive", "start-installation" })
        {
            if (step == "arrive") clock.FixedUtcNow = plan.AppointmentAt.ToUniversalTime();
                Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/trip/" + step,
                    new FieldVersion(await Revision(), step == "arrive" ? [image] : null))).StatusCode);
        }
        var work = await Work();
        Assert.False(work.GetProperty("requiresActualBoundary").GetBoolean());
        Assert.Equal(JsonValueKind.Null, work.GetProperty("verification").ValueKind);
        var officialBoundary = await db.Zones.Where(x => x.Id == zone.ZoneId).Select(x => x.BoundaryGeoJson).SingleAsync();
        Assert.NotNull(officialBoundary);
        var reportId = report.GetProperty("id").GetInt32();
        var serialId = await db.Set<InstallationStockSerial>().Where(x => x.ReportId == reportId && x.Device.DeviceCode == device.DeviceCode)
            .Select(x => x.Id).SingleAsync();
        int? newSensorGatewayId = null;
        int? newSensorNodeId = null;
        var oldChannelId = existingGateways is null ? (int?)null : await db.SensorChannels
            .Where(x => x.SensorNodeId == existingGateways.SensorNodeId && x.ChannelCode == "channel")
            .Select(x => (int?)x.Id).SingleOrDefaultAsync();
        var oldRegistrationId = existingGateways is null ? (int?)null : await db.GatewaySensorRegistrations
            .Where(x => x.UavGatewayId == existingGateways.UavGatewayId && x.SensorGatewayId == existingGateways.SensorGatewayId && x.RevokedAt == null)
            .Select(x => (int?)x.Id).SingleOrDefaultAsync();
        var farmUavSetupsBefore = existingGateways is null ? 0 : await db.Set<ElectronicRentalFarmSerial>()
            .CountAsync(x => x.Setup.GatewayId == existingGateways.UavGatewayId && x.Setup.ReleasedAt == null);
        if (gatewayScenario == 2)
        {
            var newSensorGateway = new Gateway { Code = code + "-supplement-sg002", Name = "Supplement Sensor Gateway",
                GatewayType = "SENSOR_GATEWAY", Status = "READY", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(newSensorGateway);
            await db.SaveChangesAsync();
            newSensorGatewayId = newSensorGateway.Id;
            var gatewaySerialId = await db.Set<InstallationStockSerial>().Where(x => x.ReportId == reportId &&
                x.Device.DeviceCode == sensorGatewayDevice!.DeviceCode).Select(x => x.Id).SingleAsync();
            using var configuredGateway = await tech.PutAsJsonAsync(field + "/devices/" + gatewaySerialId,
                new FieldSetup(await Revision(), "gateway", newSensorGateway.Code, 10, 106, null, true, null));
            Assert.Equal(HttpStatusCode.NoContent, configuredGateway.StatusCode);
            await db.Gateways.Where(x => x.Id == newSensorGateway.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.LastSeenAt, clock.GetUtcNow().AddSeconds(1)));
            var nodeSetup = new FieldSetup(await Revision(), "sensor", code + "-supplement-node", 10, 106,
                [new(code, "b12-channel")], true, null, existingGateways!.UavGatewayId, newSensorGateway.Id);
            var farmGateway = existingGateways ?? throw new InvalidOperationException("Expected existing Farm gateway fixture.");
            using (var wrongJobSerial = await tech.PutAsJsonAsync(field + "/devices/" + farmGateway.UavSerialId, nodeSetup))
                Assert.Equal(HttpStatusCode.Conflict, wrongJobSerial.StatusCode);
            var foreignUav = new Gateway { Code = code + "-foreign-uav", Name = "Foreign Farm UAV Gateway",
                GatewayType = "UAV_GATEWAY", Status = "READY", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(foreignUav);
            await db.SaveChangesAsync();
            using (var foreignGateway = await tech.PutAsJsonAsync(field + "/devices/" + serialId,
                nodeSetup with { UavGatewayId = foreignUav.Id }))
                Assert.Equal(HttpStatusCode.Conflict, foreignGateway.StatusCode);
            using var configuredNode = await tech.PutAsJsonAsync(field + "/devices/" + serialId, nodeSetup);
            Assert.True(configuredNode.StatusCode == HttpStatusCode.NoContent, await configuredNode.Content.ReadAsStringAsync());
            newSensorNodeId = await db.SensorNodes.Where(x => x.DeviceCode == code + "-supplement-node").Select(x => (int?)x.Id).SingleAsync();
            var retrySetup = nodeSetup with { ExpectedRevision = await Revision() };
            using var repeated = await tech.PutAsJsonAsync(field + "/devices/" + serialId, retrySetup);
            Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
            Assert.Equal(1, await db.GatewaySensorRegistrations.CountAsync(x => x.UavGatewayId == existingGateways.UavGatewayId &&
                x.SensorGatewayId == newSensorGateway.Id && x.SensorNodeId == newSensorNodeId && x.RevokedAt == null));
        }
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(field + "/devices/" + serialId,
                new FieldSetup(await Revision(), "sensor", existingGateways?.SensorNodeCode ?? code, 10, 106,
                    [new(code, "b12-channel")], true, null))).StatusCode);
        }
        var pending = await db.SensorChannels.AsNoTracking().SingleAsync(x => x.ChannelCode == "b12-channel" && x.PendingRentalSupplementId == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/sensor-channels/{pending.Id}/history")).StatusCode);
        if (existingGateways is not null)
        {
            Assert.NotNull(oldChannelId);
            Assert.NotNull(oldRegistrationId);
            Assert.Equal(oldRegistrationId, await db.GatewaySensorRegistrations.Where(x => x.Id == oldRegistrationId)
                .Select(x => (int?)x.Id).SingleOrDefaultAsync());
            Assert.Null(await db.GatewaySensorRegistrations.Where(x => x.Id == oldRegistrationId).Select(x => x.RevokedAt).SingleAsync());
            Assert.Equal(1, await db.Set<ElectronicRentalFarmSerial>().CountAsync(x => x.Setup.GatewayId == existingGateways.UavGatewayId && x.Setup.ReleasedAt == null));
            Assert.Equal(farmUavSetupsBefore, await db.Set<ElectronicRentalFarmSerial>()
                .CountAsync(x => x.Setup.GatewayId == existingGateways.UavGatewayId && x.Setup.ReleasedAt == null));
            Assert.True(await db.SensorChannels.AnyAsync(x => x.Id == oldChannelId && x.IsActive));
            Assert.Equal(gatewayScenario == 2 ? newSensorNodeId : existingGateways.SensorNodeId,
                await db.Set<InstallationDeviceSetup>().Where(x => x.StockSerialId == serialId && x.ReleasedAt == null)
                .Select(x => x.SensorNodeId).SingleAsync());
            await factory.SeedDeviceCredentialAsync(existingGateways.UavGatewayId);
            using var deviceClient = createDeviceClient();
            deviceClient.DefaultRequestHeaders.Add("X-Gateway-Code", existingGateways.UavGatewayCode);
            deviceClient.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
            var beforeActivationTargets = (await ReadAsync(await deviceClient.GetAsync(
                $"/api/device/gateways/{existingGateways.UavGatewayId}/collection-targets"))).EnumerateArray().ToArray();
            var oldTarget = Assert.Single(beforeActivationTargets);
            Assert.Equal(existingGateways.SensorGatewayId, oldTarget.GetProperty("sensorGatewayId").GetInt32());
            Assert.Equal(existingGateways.SensorNodeId, oldTarget.GetProperty("sensorNodeId").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/sensor-channels/{oldChannelId}/history")).StatusCode);
            if (newSensorGatewayId.HasValue)
            {
                Assert.DoesNotContain(beforeActivationTargets, x => x.GetProperty("sensorGatewayId").GetInt32() == newSensorGatewayId);
                var newLink = await db.GatewaySensorRegistrations.SingleAsync(x => x.SensorGatewayId == newSensorGatewayId && x.RevokedAt == null);
                Assert.Equal(existingGateways.UavGatewayId, newLink.UavGatewayId);
                Assert.Equal(newSensorNodeId, newLink.SensorNodeId);
            }
        }
        var gatewayId = await db.Gateways.Where(x => x.Code == code + "-fresh").Select(x => x.Id).SingleAsync();
        var now = clock.GetUtcNow();
        db.Add(new SensorReading { SensorChannelId = pending.Id, GatewayId = gatewayId, Purpose = SensorReadingPurpose.Operational, SourceRecordKey = "supplement-" + code,
            Value = 13, MeasuredAt = now, CollectedAt = now, ReceivedAt = now, IsValid = true });
        await db.SaveChangesAsync();
        using var submittedSupplementReport = await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Thiết bị bổ sung", null, null, [image]));
        Assert.True(submittedSupplementReport.StatusCode == HttpStatusCode.NoContent,
            await submittedSupplementReport.Content.ReadAsStringAsync());
        var technical = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), technical, true, null))).StatusCode);
        var acceptance = $"/api/installation-acceptances/{jobId}";
        var round = (await ReadAsync(await owner.GetAsync(acceptance))).GetProperty("round");
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(acceptance + "/decision", new AcceptanceDecision(
            round.GetProperty("id").GetInt32(), round.GetProperty("reportRevision").GetInt32(), true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path + "/documents/1")).StatusCode);
        if (edge is not null)
        {
            var vietnam = TimeSpan.FromHours(7);
            var tomorrow = clock.GetUtcNow().ToOffset(vietnam).Date.AddDays(1);
            var time = edge == "late-payment" ? tomorrow.AddHours(23).AddMinutes(58) : tomorrow.AddHours(10);
            clock.FixedUtcNow = new DateTimeOffset(time, vietnam).ToUniversalTime();
            if (edge == "expired-zone")
            {
                // End on the next calendar date so the official quote remains payable.
                var nearMidnight = new DateTimeOffset(tomorrow.AddDays(1).AddMinutes(3), vietnam).ToUniversalTime();
                await db.Set<ElectronicRentalZone>().Where(x => x.Id == zone.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.EndsAt, nearMidnight));
            }
        }
        var final = await ReadAsync(await owner.PostAsync(path + "/final-quote", null));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(path + "/confirm-final",
            new { version = 1, sha256 = final.GetProperty("sha256").GetString(), accepted = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path + "/documents/1")).StatusCode);
        var setups = db.Set<InstallationDeviceSetup>().Where(x => x.StockSerialId == serialId && x.ReleasedAt == null);
        await setups.ExecuteUpdateAsync(set => set.SetProperty(x => x.FunctionalCheck, false));
        await Pay("/rent-checkout", final.GetProperty("price").GetProperty("rent").GetProperty("amountVnd").GetInt64(),
            edge == "late-payment" ? () => clock.FixedUtcNow = clock.GetUtcNow().AddMinutes(4) : null);
        if (edge == "expired-zone")
        {
            Assert.Equal("Finalizing", (await View()).GetProperty("status").GetString());
            var nowAtRetry = clock.GetUtcNow().AddMinutes(1);
            await db.Set<ElectronicRentalZone>().Where(x => x.Id == zone.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.EndsAt, nowAtRetry));
            clock.FixedUtcNow = nowAtRetry;
            await setups.ExecuteUpdateAsync(set => set.SetProperty(x => x.FunctionalCheck, true));
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(path + "/retry-activation", null)).StatusCode);
        }
        if (edge is not null)
        {
            Assert.Equal("Exception", (await View()).GetProperty("status").GetString());
            var attempts = await ReadAsync(await owner.GetAsync(path + "/payments"));
            var paid = attempts[0];
            Assert.Equal("SUCCEEDED", paid.GetProperty("status").GetString());
            Assert.Equal("fixture-b12", paid.GetProperty("providerReference").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path + "/documents/1")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(path + "/rent-checkout", null)).StatusCode);
            Assert.Empty(await db.Set<RentalInstalledSerial>().Where(x => x.RentalSupplementId == id).ToArrayAsync());
            Assert.Equal(id, await db.SensorChannels.AsNoTracking().Where(x => x.Id == pending.Id).Select(x => x.PendingRentalSupplementId).SingleAsync());
            Assert.True(await db.Notifications.AnyAsync(x => x.Subject == $"Cần xử lý thuê bổ sung #{id}"));
            return;
        }
        Assert.Equal("Finalizing", (await View()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path + "/documents/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(path + "/rent-checkout", null)).StatusCode);
        await setups.ExecuteUpdateAsync(set => set.SetProperty(x => x.FunctionalCheck, true));
        for (var retry = 0; retry < 2; retry++)
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync(path + "/retry-activation", null)).StatusCode);
        Assert.Equal("Activated", (await View()).GetProperty("status").GetString());
        Assert.Equal(officialBoundary, await db.Zones.Where(x => x.Id == zone.ZoneId).Select(x => x.BoundaryGeoJson).SingleAsync());
        var confirmationPdf = await owner.GetByteArrayAsync(path + "/documents/1");
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(confirmationPdf, 0, 5));
        var issuedQuote = (await View()).GetProperty("finalQuote");
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(confirmationPdf)),
            issuedQuote.GetProperty("pdfSha256").GetString());
        Assert.Contains((await ReadAsync(await owner.GetAsync($"/api/rental-supplements/contract/{zone.ElectronicRentalId}"))).EnumerateArray(),
            row => row.GetProperty("id").GetInt32() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path + "/documents/1")).StatusCode);
        Assert.Equal(originalCounts, (await db.Farms.CountAsync(), await db.Zones.CountAsync(), await db.RentalContracts.CountAsync()));
        Assert.Equal(gatewayScenario == 2 ? 2 : 1,
            await db.Set<RentalInstalledSerial>().CountAsync(x => x.RentalSupplementId == id));
        Assert.Null(await db.SensorChannels.AsNoTracking().Where(x => x.Id == pending.Id).Select(x => x.PendingRentalSupplementId).SingleAsync());
        if (existingGateways is not null)
        {
            Assert.Equal(gatewayScenario == 2 ? 2 : 1,
                await db.Set<RentalInstalledSerial>().CountAsync(x => x.RentalSupplementId == id));
            Assert.Equal(gatewayScenario == 2 ? 2 : 1,
                await db.GatewaySensorRegistrations.CountAsync(x => x.UavGatewayId == existingGateways.UavGatewayId && x.RevokedAt == null));
            Assert.Equal(farmUavSetupsBefore, await db.Set<ElectronicRentalFarmSerial>()
                .CountAsync(x => x.Setup.GatewayId == existingGateways.UavGatewayId && x.Setup.ReleasedAt == null));
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/sensor-channels/{pending.Id}/history")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/sensor-channels/{oldChannelId}/history")).StatusCode);
            using var finalDeviceClient = createDeviceClient();
            finalDeviceClient.DefaultRequestHeaders.Add("X-Gateway-Code", existingGateways.UavGatewayCode);
            finalDeviceClient.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
            var afterActivationTargets = (await ReadAsync(await finalDeviceClient.GetAsync(
                $"/api/device/gateways/{existingGateways.UavGatewayId}/collection-targets"))).EnumerateArray().ToArray();
            Assert.Equal(gatewayScenario == 2 ? 2 : 1, afterActivationTargets.Length);
            Assert.Contains(afterActivationTargets, x => x.GetProperty("sensorGatewayId").GetInt32() == existingGateways.SensorGatewayId &&
                x.GetProperty("sensorNodeId").GetInt32() == existingGateways.SensorNodeId);
            if (newSensorGatewayId.HasValue)
                Assert.Contains(afterActivationTargets, x => x.GetProperty("sensorGatewayId").GetInt32() == newSensorGatewayId &&
                    x.GetProperty("sensorNodeId").GetInt32() == newSensorNodeId);
            var farmId = await db.Zones.Where(x => x.Id == zone.ZoneId).Select(x => x.FarmId).SingleAsync();
            var missionNodeId = gatewayScenario == 2 ? newSensorNodeId!.Value : existingGateways.SensorNodeId;
            var missionPlan = new
            {
                name = "Rental supplement authorization check", farmId, zoneId = zone.ZoneId, uavId = existingGateways.UavId,
                gatewayId = existingGateways.UavGatewayId, sensorNodeIds = new[] { missionNodeId },
                targetAssignments = new[] { new { sensorNodeId = missionNodeId, waypointSequenceNo = 1, sequenceNo = 1 } },
                waypoints = new[] { new { sequenceNo = 1, latitude = 10m, longitude = 106m, altitudeM = 10m } }
            };
            var mission = await ReadAsync(await owner.PostAsJsonAsync("/api/missions", missionPlan));
            var missionId = mission.GetProperty("id").GetInt32();
            var scheduledStart = clock.GetUtcNow().AddMinutes(10);
            using var missionSchedule = await owner.PostAsJsonAsync($"/api/missions/{missionId}/schedule",
                new { scheduledStartAt = scheduledStart, scheduledEndAt = scheduledStart.AddMinutes(10) });
            Assert.True(missionSchedule.IsSuccessStatusCode,
                await missionSchedule.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task B11_Revokes_unsigned_version_and_signs_only_the_replacement()
    {
        var (proposalId, _, _) = await SeedPaidAsync("owner@example.com");
        using var admin = await LoginAsync("admin@example.com");
        using var owner = await LoginAsync("owner@example.com");
        var dossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{proposalId}/confirm-paid", new ConfirmPaidDossier(1)));
        var endpoint = await PublishAndSignAsync(admin, owner, dossier.GetProperty("installationRequestId").GetInt32(), replaceUnsigned: true);
        var history = await ReadAsync(await admin.GetAsync(endpoint + "/document-history"));
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal(2, history[0].GetProperty("version").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, history[0].GetProperty("acceptedAt").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, history[1].GetProperty("revokedAt").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(endpoint + "/document-history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(endpoint + "/documents/1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(endpoint + "/documents/1")).StatusCode);
        var signed = await owner.GetByteArrayAsync(endpoint + "/documents/2?confirmation=true");
        Assert.True(signed.AsSpan().StartsWith("%PDF"u8));
        Assert.NotEqual(await owner.GetByteArrayAsync(endpoint + "/documents/2"), signed);
    }

    [Theory]
    [InlineData(390, true)]
    [InlineData(768, false)]
    [InlineData(1440, true)]
    public async Task B11_Contract_browser_reviews_signs_and_exports_paginated_multizone_pdf(int width, bool cropFlex)
    {
        if (Environment.GetEnvironmentVariable("B941_BROWSER_SCRIPT") is not { Length: > 0 } script) return;
        using var host = factory.WithWebHostBuilder(_ => { });
        host.UseKestrel(0);
        using var admin = await LoginAsync("admin@example.com", host.CreateClient());
        var (proposalId, _, holdId) = await SeedPaidAsync("owner@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var proposal = await db.DeviceProposals.SingleAsync(row => row.Id == proposalId);
        var report = await db.Set<OnlineConsultationReport>().SingleAsync(row => row.Id == proposal.SourceReportId);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var content = JsonSerializer.Deserialize<OnlineReportContent>(report.ContentJson, json)!;
        static BoundaryPolygon Rectangle(double x, double y, double w, double h) =>
            new("Polygon", [[[x, y], [x + w, y], [x + w, y + h], [x, y + h], [x, y]]]);
        var zones = Enumerable.Range(0, 3).Select(index => content.Zones[0] with
        {
            Key = Guid.NewGuid(), Name = $"Zone {(char)('A' + index)}", DeclaredAreaHa = 0.8m + index,
            Boundary = Rectangle(106 + index * .004, 10, .003, .003)
        }).ToArray();
        report.ContentJson = JsonSerializer.Serialize(content with
        {
            Boundary = Rectangle(105.999, 9.999, .015, .006), Zones = zones
        }, json);
        var previous = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!, json)![0];
        var approved = zones.Select((zone, index) =>
        {
            var months = 3 + index * 2;
            var devices = Enumerable.Range(1, 26).Select(number =>
                new ApprovedRentalDevice(previous.Devices[0].Snapshot with
                {
                    ProductName = "Cảm biến giám sát điều kiện vi khí hậu và độ ẩm trong vùng canh tác " + number,
                    Sku = $"SF-{index + 1}-{number:00}"
                }, 55000 * months)).ToArray();
            var zoneRent = (long)devices.Sum(row => row.TermTotalVnd);
            var package = cropFlex && index == 0 && previous.CropFlex is { } source ? source with
            {
                RentalBaseVnd = zoneRent, EnrollmentFeeVnd = zoneRent * source.PackageRateBps / 10000,
                SupportLimitVnd = zoneRent * source.SupportRateBps / 10000,
                ZoneTotalVnd = zoneRent + zoneRent * source.PackageRateBps / 10000
            } : null;
            return new ApprovedRentalZone(zone.Key, previous.SurveyZoneId + index, zone.Name, months,
                devices.Length * 55000, zoneRent, package, devices);
        }).ToArray();
        var shared = new ApprovedRentalFarm(7, 120000, 840000,
            [new ApprovedRentalDevice(previous.Devices[0].Snapshot with
            { ProductName = "UAV khảo sát dùng chung", Sku = "SF-UAV", MonthlyRentVnd = 120000 }, 840000)]);
        proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(approved, json);
        proposal.ApprovedRentalFarmJson = JsonSerializer.Serialize(shared, json);
        var deposit = await db.Set<RentalDeposit>().SingleAsync(row => row.HoldId == holdId);
        var rent = (long)(approved.Sum(row => row.RentalTotalVnd) + shared.RentalTotalVnd);
        var feeTotal = approved.Sum(row => row.CropFlexFeeVnd);
        var depositTotal = rent * 3 / 10;
        db.Entry(deposit).Property(row => row.RentalVnd).CurrentValue = rent;
        db.Entry(deposit).Property(row => row.CropFlexFeeVnd).CurrentValue = feeTotal;
        db.Entry(deposit).Property(row => row.DepositVnd).CurrentValue = depositTotal;
        db.Entry(deposit).Property(row => row.InitialPaymentVnd).CurrentValue = depositTotal + feeTotal;
        db.Entry(deposit).Property(row => row.RemainingVnd).CurrentValue = rent - depositTotal;
        var payment = await db.Set<PayOsTransaction>().SingleAsync(row => row.RentalProposalId == proposalId);
        payment.ProviderAmountVnd = payment.AmountVnd = deposit.InitialPaymentVnd;
        await db.SaveChangesAsync();
        var dossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{proposalId}/confirm-paid", new ConfirmPaidDossier(1)));
        var requestId = dossier.GetProperty("installationRequestId").GetInt32();
        var gatePath = $"/api/electronic-rentals/assignment/{requestId}";
        var gate = await ReadAsync(await admin.GetAsync(gatePath));
        Assert.False(gate.GetProperty("canAssign").GetBoolean());
        var contract = gate.GetProperty("contractId").GetInt32();
        await RunB941BrowserAsync(script, admin.BaseAddress!, contract, width);
        Assert.True((await ReadAsync(await admin.GetAsync(gatePath))).GetProperty("canAssign").GetBoolean());
        var pdf = await admin.GetByteArrayAsync($"/api/electronic-rentals/{contract}/documents/2");
        using var parsed = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(pdf));
        Assert.True(parsed.PageCount >= 5);
        var output = Environment.GetEnvironmentVariable("B941_PDF_OUTPUT")!;
        await File.WriteAllBytesAsync(Path.Combine(output, $"smartfarm-{width}-{(cropFlex ? "cropflex" : "standard")}.pdf"), pdf);
    }

    [Fact]
    public async Task B941_Payment_schedule_uses_frozen_rates_through_checkout_and_contracts()
    {
        if (Environment.GetEnvironmentVariable("B941_BROWSER_SCRIPT") is not { Length: > 0 } script) return;
        var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IPayOsClient>(provider)));
        host.UseKestrel(0);
        using var admin = await LoginAsync("admin@example.com", host.CreateClient());
        using var guest = host.CreateClient();
        const string policyPath = "/api/admin/rental-deposit-policies/current";
        await RentalTemplateFixture.SeedAsync(factory);
        using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        async Task<(int Id, string Path)> ConfirmQuote(string name, long cropFlex, bool sharedFarm = false)
        {
            // Start with an approved quotation fixture. The HTTP workflow creates the hold, deposit and checkout.
            var (id, _, _) = await SeedPaidAsync("owner@example.com", months: 4, depositCase: (name, cropFlex, sharedFarm));
            var consultationId = await db.DeviceProposals.Where(row => row.Id == id).Select(row => row.ConsultationId).SingleAsync();
            var path = $"/api/consultations/{consultationId}/proposals/{id}";
            using var confirmed = await admin.PostAsync(path + "/stock-hold", null);
            if (cropFlex > 0)
                Assert.Equal(HttpStatusCode.Conflict, confirmed.StatusCode);
            else
                Assert.True(confirmed.IsSuccessStatusCode, await confirmed.Content.ReadAsStringAsync());
            return (id, path);
        }

        var farm = await ConfirmQuote("Farm", 0, sharedFarm: true);
        var farmQuote = await ReadAsync(await admin.GetAsync(farm.Path));
        Assert.Equal(10000000, farmQuote.GetProperty("rentalTotalVnd").GetInt64());
        Assert.Equal(2000000, farmQuote.GetProperty("farmEquipment").GetProperty("rentalTotalVnd").GetInt64());
        Assert.Equal(8000000, farmQuote.GetProperty("zones").EnumerateArray().Sum(zone => zone.GetProperty("rentalTotalVnd").GetInt64()));
        Assert.Equal(3000000, farmQuote.GetProperty("depositOverview").GetProperty("depositVnd").GetInt64());
        using var blockedFarm = await admin.PostAsync(farm.Path + "/deposit-payment", null);
        Assert.Equal(HttpStatusCode.Conflict, blockedFarm.StatusCode);
        Assert.Equal(0, provider.Creates);

        var a = await ConfirmQuote("A", 0);
        await RentalTemplateFixture.ChangeRateAsync(admin, 3500);
        var middle = await ConfirmQuote("Rate35", 0);
        await RentalTemplateFixture.ChangeRateAsync(admin, 4000);
        var forty = await ReadAsync(await admin.GetAsync(policyPath));
        Assert.Equal(4000, forty.GetProperty("rateBps").GetInt32());
        var b = await ConfirmQuote("B", 0);
        var flex = await ConfirmQuote("CropFlex", 429000);
        using var retiredCheckout = await admin.PostAsync(flex.Path + "/deposit-payment", null);
        Assert.Equal(HttpStatusCode.Conflict, retiredCheckout.StatusCode);
        Assert.Equal(3, provider.Creates);

        foreach (var (name, plan, rate, deposit, remaining, fee) in new[]
        {
            ("A", a, 3000, 6687000L, 15603000L, 0L),
            ("Rate35", middle, 3500, 7801500L, 14488500L, 0L),
            ("B", b, 4000, 8916000L, 13374000L, 0L)
        })
        {
            var quote = await ReadAsync(await admin.GetAsync(plan.Path));
            Assert.Equal(22290000, quote.GetProperty("rentalTotalVnd").GetInt64());
            Assert.Equal(22290000, quote.GetProperty("zones").EnumerateArray().Sum(zone => zone.GetProperty("rentalTotalVnd").GetInt64()));
            var snapshot = quote.GetProperty("depositOverview");
            Assert.Equal(rate, snapshot.GetProperty("rateBps").GetInt32());
            Assert.Equal(deposit, snapshot.GetProperty("depositVnd").GetInt64());
            Assert.Equal(remaining, snapshot.GetProperty("remainingVnd").GetInt64());
            Assert.Equal(fee, snapshot.GetProperty("cropFlexFeeVnd").GetInt64());
            Assert.Equal(deposit + fee, snapshot.GetProperty("initialPaymentVnd").GetInt64());
            var checkout = await ReadAsync(await admin.GetAsync(plan.Path + "/deposit-payment"));
            var order = checkout.GetProperty("orderCode").GetInt64();
            var link = checkout.GetProperty("paymentLinkId").GetString()!;
            var paymentDetails = await ReadAsync(await admin.GetAsync(plan.Path + "/deposit-payment/details"));
            var transaction = Assert.Single(paymentDetails.GetProperty("transactions").EnumerateArray());
            Assert.Equal(deposit + fee, transaction.GetProperty("amountVnd").GetInt64());
            var providerOrder = await provider.GetPaymentStatusAsync(order, default);
            Assert.Equal(deposit + fee, providerOrder.AmountVnd);
            var callback = new PayOsVerifiedWebhook(true, "00", order, deposit + fee, link,
                $"b941-deposit-{name}", DateTimeOffset.UtcNow.ToString("O"));
            using var webhook = await guest.PostAsJsonAsync("/api/payments/payos/webhook", callback,
                new JsonSerializerOptions());
            Assert.True(webhook.IsSuccessStatusCode, await webhook.Content.ReadAsStringAsync());
            var confirmedPayment = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(row => row.OrderCode == order);
            Assert.Equal("SUCCEEDED", confirmedPayment.Status);
            Assert.Equal(deposit + fee, confirmedPayment.ProviderAmountVnd);
            var dossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{plan.Id}/confirm-paid", new ConfirmPaidDossier(1)));
            var gatePath = $"/api/electronic-rentals/assignment/{dossier.GetProperty("installationRequestId").GetInt32()}";
            var gate = await ReadAsync(await admin.GetAsync(gatePath));
            await RunB941BrowserAsync(script, admin.BaseAddress!, gate.GetProperty("contractId").GetInt32(), 1440, name);
            var after = (await ReadAsync(await admin.GetAsync(plan.Path))).GetProperty("depositOverview");
            foreach (var key in new[] { "rateBps", "depositVnd", "initialPaymentVnd", "remainingVnd", "cropFlexFeeVnd" })
                Assert.Equal(snapshot.GetProperty(key).GetInt64(), after.GetProperty(key).GetInt64());
            Assert.True((await ReadAsync(await admin.GetAsync(gatePath))).GetProperty("canAssign").GetBoolean());
            Console.WriteLine($"Option {name}: rental=22290000 VND; rate={rate} bps; deposit={deposit}; CropFlex={fee}; checkout={deposit + fee}; remaining={remaining}.");
        }
    }

    private static async Task RunB941BrowserAsync(string script, Uri backend, int contract, int width, string? financialCase = null)
    {
        var process = new System.Diagnostics.ProcessStartInfo("node") { UseShellExecute = false };
        process.ArgumentList.Add(script);
        process.Environment["B941_BACKEND"] = backend.GetLeftPart(UriPartial.Authority);
        process.Environment["B941_CONTRACT"] = contract.ToString();
        process.Environment["B941_WIDTH"] = width.ToString();
        if (financialCase is not null) process.Environment["B941_FINANCIAL_CASE"] = financialCase;
        using var browser = System.Diagnostics.Process.Start(process)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await browser.WaitForExitAsync(timeout.Token); }
        finally { if (!browser.HasExited) browser.Kill(entireProcessTree: true); }
        Assert.Equal(0, browser.ExitCode);
    }

    [Fact]
    public async Task B941_New_video_terms_leave_signed_legacy_documents_unchanged()
    {
        using var admin = await LoginAsync("admin@example.com");
        using var owner = await LoginAsync("owner@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        async Task<int> ConfirmDossier()
        {
            var (proposalId, _, _) = await SeedPaidAsync("owner@example.com");
            var dossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{proposalId}/confirm-paid", new ConfirmPaidDossier(1)));
            return dossier.GetProperty("installationRequestId").GetInt32();
        }

        var legacyPath = await PublishAndSignAsync(admin, owner, await ConfirmDossier());
        var priorId = (await ReadAsync(await owner.GetAsync(legacyPath))).GetProperty("document").GetProperty("termsVersionId").GetInt32();
        var version = await db.Set<RentalTermsVersion>().SingleAsync(x => x.Id == priorId);
        var historical = await db.Set<RentalDocument>().SingleAsync(x => x.TermsVersionId == priorId);
        // Seed the bytes and consent of an agreement issued before the current format.
        version.VideoPolicyVersion = 0;
        version.Terms = "Điều 1. Nội dung lịch sử";
        historical.Content = "ĐIỀU 1. THÔNG TIN CÁC BÊN\nĐiều 1. Nội dung lịch sử của hợp đồng đã ký.";
        historical.Pdf = FarmMonitoring.Infrastructure.ElectronicRentalPdf.Generate("HỢP ĐỒNG THUÊ THIẾT BỊ", historical.Content);
        historical.Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(historical.Pdf));
        historical.ConfirmationPdf = FarmMonitoring.Infrastructure.ElectronicRentalPdf.Generate("XÁC NHẬN HỢP ĐỒNG ĐIỆN TỬ", historical.Sha256);
        await db.SaveChangesAsync();
        var legacyReceipt = await owner.GetByteArrayAsync(legacyPath + "/documents/1?confirmation=true");
        var legacyInfo = (await ReadAsync(await owner.GetAsync(legacyPath))).GetProperty("document");
        var legacyBytes = await owner.GetByteArrayAsync(legacyPath + "/documents/1");
        var legacyTermsId = legacyInfo.GetProperty("termsVersionId").GetInt32();
        var currentPath = await PublishAndSignAsync(admin, owner, await ConfirmDossier());
        var currentInfo = (await ReadAsync(await owner.GetAsync(currentPath))).GetProperty("document");
        var currentTermsId = currentInfo.GetProperty("termsVersionId").GetInt32();
        Assert.NotEqual(legacyTermsId, currentTermsId);
        Assert.Equal(RentalTermsVersion.FirstWeekVideoPolicy, await db.Set<RentalTermsVersion>().Where(row => row.Id == currentTermsId)
            .Select(row => row.VideoPolicyVersion).SingleAsync());
        var legacy = await db.Set<RentalDocument>().AsNoTracking().SingleAsync(row => row.TermsVersionId == legacyTermsId);
        var current = await db.Set<RentalDocument>().AsNoTracking().SingleAsync(row => row.TermsVersionId == currentTermsId);
        Assert.Contains("Nội dung lịch sử", legacy.Content);
        Assert.Contains("08 giờ 00, 12 giờ 00 và 16 giờ 00", current.Content);
        Assert.Contains("bảy ngày liên tiếp đầu tiên", current.Content);
        Assert.Contains("21 video", current.Content);
        Assert.Contains("chuyến bay bổ sung", current.Content);
        Assert.Contains("Thời hạn lưu video mặc định là 30 ngày kể từ ngày tải lên", current.Content);
        Assert.Contains("Thời hạn 90 ngày cho video chuyến bay trả phí chỉ áp dụng khi được xác nhận trong báo giá", current.Content);
        Assert.Equal(legacyReceipt, await owner.GetByteArrayAsync(legacyPath + "/documents/1?confirmation=true"));
        Assert.Equal(legacyBytes, await owner.GetByteArrayAsync(legacyPath + "/documents/1"));
        Assert.Equal(legacyInfo.GetProperty("sha256").GetString(),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(legacyBytes)));
        Assert.Equal(legacyInfo.GetProperty("acceptedAt").GetString(),
            (await ReadAsync(await owner.GetAsync(legacyPath))).GetProperty("document").GetProperty("acceptedAt").GetString());
    }

    [Fact]
    public async Task RentalTermsValidationIdentifiesInvalidFieldsWithoutCreatingAVersion()
    {
        using var admin = await LoginAsync("admin@example.com");
        const string endpoint = "/api/electronic-rentals/terms";
        var before = await ReadAsync(await admin.GetAsync(endpoint + "/history"));
        var current = await ReadAsync(await admin.GetAsync(endpoint));
        var expectedVersion = current.ValueKind == JsonValueKind.Null ? 0 : current.GetProperty("id").GetInt32();
        var input = new
        {
            company = "SmartFarm", address = "Cần Thơ", representative = "Đại diện kiểm thử",
            contact = "support@example.test", taxId = "", terms = (await ReadAsync(await admin.GetAsync(endpoint + "/template"))).GetString(),
            expectedVersion
        };
        using var invalid = await RentalTemplateFixture.SubmitAsync(admin, input with
        {
            company = " ", address = "", representative = new string('x', 301), contact = " ",
            terms = ""
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problems = (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray().ToArray();
        Assert.Equal(new[] { "address", "company", "contact", "representative", "taxId", "terms" },
            problems.Select(problem => problem.GetProperty("field").GetString()).Order(StringComparer.Ordinal));
        Assert.All(problems, problem => Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("message").GetString())));
        using var tooLong = await RentalTemplateFixture.SubmitAsync(admin, input with { terms = new string('x', 32001) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("32.000", await tooLong.Content.ReadAsStringAsync());
        using var missingTax = await RentalTemplateFixture.SubmitAsync(admin, input);
        Assert.Equal(HttpStatusCode.BadRequest, missingTax.StatusCode);
        var taxProblem = (await missingTax.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")[0];
        Assert.Equal("taxId", taxProblem.GetProperty("field").GetString());
        Assert.Equal("Cần nhập mã số thuế.", taxProblem.GetProperty("message").GetString());

        using var invalidVersion = await RentalTemplateFixture.SubmitAsync(admin, input with { taxId = "1234567890", expectedVersion = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidVersion.StatusCode);
        Assert.Contains("xác nhận", await invalidVersion.Content.ReadAsStringAsync());
        using var nonDemo = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<FarmMonitoring.Infrastructure.RentalDocumentSettings>(options => options.Demonstration = false)));
        using var nonDemoAdmin = await LoginAsync("admin@example.com", nonDemo.CreateClient());
        using var simulatedTaxOutsideDemo = await RentalTemplateFixture.SubmitAsync(nonDemoAdmin, input with { taxId = "0000000000" });
        Assert.Equal(HttpStatusCode.BadRequest, simulatedTaxOutsideDemo.StatusCode);
        Assert.Contains("chỉ dùng cho hồ sơ mô phỏng",
            (await simulatedTaxOutsideDemo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Equal(before.GetRawText(), (await ReadAsync(await admin.GetAsync(endpoint + "/history"))).GetRawText());
    }

    [Fact]
    public void ForfeitureRequiresAnUnqualifiedCompleteProvision()
    {
        const string original = "Nếu bên thuê không hoàn tất thanh toán đợt 2 và hợp đồng bị hủy theo thỏa thuận này, tiền cọc đã thanh toán không được hoàn lại.";
        const string equivalent = "Trường hợp Bên B không hoàn thành nghĩa vụ thanh toán đợt thứ hai đúng hạn và hợp đồng bị hủy theo thỏa thuận, Bên A được giữ lại khoản tiền đặt cọc đã thanh toán.";
        Assert.True(RentalTermsContent.HasForfeiture(original));
        Assert.True(RentalTermsContent.HasForfeiture(original.Replace("đợt 2", "đợt\n 2")));
        Assert.False(RentalTermsContent.HasForfeiture(original, requireLegacyFee: true));
        var legacy = original.Replace("tiền cọc", "tiền cọc và phí CropFlex") + " Quyền lợi CropFlex không được kích hoạt.";
        Assert.True(RentalTermsContent.HasForfeiture(legacy, requireLegacyFee: true));
        Assert.True(RentalTermsContent.HasForfeiture("Điều 3. Trách nhiệm\n3.4. " + equivalent.ToUpperInvariant().Replace(",", "  ;  ")));
        foreach (var ambiguous in new[] {
            "Không hoàn tiền.", "Không áp dụng: " + original, "Ví dụ:\n" + equivalent,
            original + " Trừ khi thiên tai.", original + "\nNgoại lệ: thiên tai.",
            original + "\nBên thuê được nhận lại tiền cọc.", equivalent + "\nBên A phải hoàn trả toàn bộ.",
            original + "\n" + equivalent, original.Replace("không được", "được"),
            equivalent.Replace("và hợp đồng bị hủy theo thỏa thuận,", ""),
            original.Replace("đợt 2", "đợt 1"), "Không áp dụng quy định sau:\n" + original })
            Assert.False(RentalTermsContent.HasForfeiture(ambiguous), ambiguous);
    }

    [Fact]
    public async Task RentalTermsPreserveForfeitureAcrossArticleCountsAndOnlyOneConcurrentEditWins()
    {
        await using var isolated = new ApiFactory();
        await isolated.InitializeAsync();
        factory = isolated;
        using var admin = await LoginAsync("admin@example.com");
        using var other = await LoginAsync("admin@example.com");
        const string endpoint = "/api/electronic-rentals/terms";
        var input = new { company = "SmartFarm", address = "Cần Thơ", taxId = "0000000000",
            representative = "Đại diện", contact = "contract@example.test", terms = "", expectedVersion = 0 };
        foreach (var count in new[] { 18, 19, 20, 25 })
        {
            var text = "Lời mở đầu\n" + string.Join("\n", Enumerable.Range(1, count)
                .Select(n => $"Điều {n}. Chủ đề {count - n}\nNội dung {n} với độ ẩm 40%."))
                + "\nNếu bên thuê không hoàn tất thanh toán đợt 2 và hợp đồng bị hủy theo thỏa thuận này, tiền cọc đã thanh toán không được hoàn lại.";
            var withoutForfeiture = text[..text.LastIndexOf('\n')];
            Assert.False(RentalTermsContent.HasForfeiture(withoutForfeiture));
            using var rejected = await RentalTemplateFixture.SubmitAsync(admin, input with { terms = withoutForfeiture });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Contains("giữ tiền cọc", await rejected.Content.ReadAsStringAsync());
            input = input with { terms = text };
            var id = (await ReadAsync(await RentalTemplateFixture.SubmitAsync(admin, input))).GetProperty("termsVersionId").GetInt32();
            var saved = await ReadAsync(await admin.GetAsync(endpoint));
            Assert.Equal(text, saved.GetProperty("terms").GetString());
            Assert.True(saved.GetProperty("nonPaymentForfeiture").GetBoolean());
            var parsed = RentalTermsContent.ReadForPublication(text)!;
            Assert.Equal("Lời mở đầu", parsed.Introduction);
            Assert.Equal(count, parsed.Articles.Count);
            input = input with { expectedVersion = id };
        }
        var results = await Task.WhenAll(RentalTemplateFixture.SubmitAsync(admin, input with { company = "Bản chỉnh sửa A" }),
            RentalTemplateFixture.SubmitAsync(other, input with { company = "Bản chỉnh sửa khác" }));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(5, (await ReadAsync(await admin.GetAsync(endpoint + "/history"))).GetArrayLength());
    }

    [Fact]
    public async Task RentalTermsSupportVariableArticleCountsAndKeepPublishedDocumentsImmutable()
    {
        // Initialization must start without versions published by other workflow tests.
        await using var isolated = new ApiFactory();
        await isolated.InitializeAsync();
        factory = isolated;
        using var admin = await LoginAsync("admin@example.com");
        using var owner = await LoginAsync("owner@example.com");
        const string terms = "/api/electronic-rentals/terms";
        using var denied = await owner.PostAsync(terms + "/initialize", null);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var ownerHistory = await owner.GetAsync(terms + "/history");
        Assert.Equal(HttpStatusCode.Forbidden, ownerHistory.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(terms + "/template")).StatusCode);
        var template = (await ReadAsync(await admin.GetAsync(terms + "/template"))).GetString()!;
        Assert.Equal(0, (await ReadAsync(await admin.GetAsync(terms + "/history"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.Gone, (await admin.PostAsync(terms + "/initialize", null)).StatusCode);
        var company = new { company = "SmartFarm", address = "Địa điểm trình diễn, Cần Thơ",
            representative = "Đại diện trình diễn", contact = "lien-he@example.test", taxId = "0000000000",
            terms = template, expectedVersion = 0 };
        Assert.Equal(HttpStatusCode.Gone, (await admin.PostAsJsonAsync(terms, company)).StatusCode);
        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => RentalTemplateFixture.SubmitAsync(admin, company)));
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.Conflict);
        var initialized = (await ReadAsync(Assert.Single(attempts, x => x.IsSuccessStatusCode))).GetProperty("termsVersionId").GetInt32();
        await using var templateScope = factory.Services.CreateAsyncScope();
        var templates = templateScope.ServiceProvider.GetRequiredService<AppDbContext>().Set<RentalTermsVersion>();
        var first = await templates.SingleAsync(x => x.Id == initialized);
        var version = await ReadAsync(await admin.GetAsync(terms + "/" + initialized));
        var content = version.GetProperty("terms").GetString()!;
        Assert.Equal("0000000000", version.GetProperty("taxId").GetString());
        Assert.Equal(company.company, version.GetProperty("company").GetString());
        Assert.Equal(19, System.Text.RegularExpressions.Regex.Matches(content, @"(?m)^Điều \d+\.").Count);
        Assert.Contains("Đối tượng hợp đồng", content);
        Assert.DoesNotContain("V3.0", content);
        Assert.Equal(FarmMonitoring.Infrastructure.RentalTemplateDocx.BusinessTerms(template.Trim()), content);
        Assert.DoesNotContain("30%", content);
        Assert.DoesNotContain("70%", content);
        Assert.Single((await ReadAsync(await admin.GetAsync(terms + "/history"))).EnumerateArray());

        var (proposalId, _, _) = await SeedPaidAsync("owner@example.com", legacyCropFlex: false, pinnedTemplate: first);
        var dossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{proposalId}/confirm-paid", new ConfirmPaidDossier(1)));
        var requestId = dossier.GetProperty("installationRequestId").GetInt32();
        var gate = await ReadAsync(await admin.GetAsync($"/api/electronic-rentals/assignment/{requestId}"));
        var endpoint = "/api/electronic-rentals/" + gate.GetProperty("contractId").GetInt32();
        var tenant = new { name = "Nguyễn Văn Kiểm Thử", identityNumber = "000000000001",
            phone = "0900000000", email = "tenant-fixture@example.test", address = "Cần Thơ" };
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(endpoint + "/tenant", tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(endpoint + "/tenant/review", new { revision = 1, approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(endpoint + "/publish", null)).StatusCode);
        var published = (await ReadAsync(await admin.GetAsync(endpoint))).GetProperty("document");
        Assert.Equal(initialized, published.GetProperty("termsVersionId").GetInt32());
        var pdf = await owner.GetByteArrayAsync(endpoint + "/documents/1");
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        await using var scope = factory.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<RentalDocument>().SingleAsync();
        AssertTermsBody(stored.Content, 19);
        Assert.True(RentalTermsContent.HasForfeiture(stored.Content));
        Assert.Contains(content.ReplaceLineEndings("\n").Split("Điều 1.")[0].Trim(), stored.Content);

        using var signed = await owner.PostAsJsonAsync(endpoint + "/confirm", new
        {
            version = 1, sha256 = published.GetProperty("sha256").GetString(), agreed = true
        });
        Assert.Equal(HttpStatusCode.NoContent, signed.StatusCode);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        const string retired = "Phiên bản V2.1. Điều khoản thuê trước khi áp dụng bố cục V3.0.";
        var legacy = new RentalTermsVersion
        {
            Company = "SmartFarm", Address = "Cần Thơ", TaxId = "0000000000", Representative = "Đại diện kiểm thử",
            Contact = "test@example.test", Terms = retired, AuthorId = version.GetProperty("authorId").GetInt32(),
            DepositPolicyVersionId = first.DepositPolicyVersionId, CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(legacy);
        await db.SaveChangesAsync();

        var (nextProposal, _, _) = await SeedPaidAsync("owner@example.com", legacyCropFlex: false, pinnedTemplate: legacy);
        var nextDossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{nextProposal}/confirm-paid", new ConfirmPaidDossier(1)));
        var nextRequestId = nextDossier.GetProperty("installationRequestId").GetInt32();
        var nextGate = await ReadAsync(await admin.GetAsync($"/api/electronic-rentals/assignment/{nextRequestId}"));
        var next = "/api/electronic-rentals/" + nextGate.GetProperty("contractId").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(next + "/tenant", tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(next + "/tenant/review", new { revision = 1, approve = true })).StatusCode);
        var blocked = await ReadAsync(await admin.GetAsync(next));
        Assert.True(blocked.GetProperty("termsReviewRequired").GetBoolean());
        Assert.False(blocked.GetProperty("canPublish").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(next + "/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(next + "/documents/1")).StatusCode);

        var input = new { company = "SmartFarm", address = "Địa điểm trình diễn, Cần Thơ", taxId = "0000000000",
            representative = "Đại diện trình diễn", contact = "lien-he@example.test", terms = content, expectedVersion = legacy.Id };
        Assert.Equal(HttpStatusCode.BadRequest, (await RentalTemplateFixture.SubmitAsync(admin, input with { terms = retired })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RentalTemplateFixture.SubmitAsync(admin, input with
        {
            terms = content.Replace("Điều 19.", "Điều 18.", StringComparison.Ordinal)
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await RentalTemplateFixture.SubmitAsync(admin, input with { expectedVersion = initialized })).StatusCode);
        var markdown = System.Text.RegularExpressions.Regex.Replace(
            content,
            @"(?m)^(Điều [0-9]+\.)", "## $1")
            + "\n\n## Điều 20. Đầu mối trao đổi\n\nHai bên dùng thông tin liên hệ đã xác nhận.";
        Assert.Equal(HttpStatusCode.BadRequest, (await RentalTemplateFixture.SubmitAsync(admin, input with
        {
            terms = "Điều 1. Thanh toán\n\nTiền đặt cọc là 30%."
        })).StatusCode);
        var revised = (await ReadAsync(await RentalTemplateFixture.SubmitAsync(admin, input with { terms = markdown }, 4000))).GetProperty("termsVersionId");
        var saved = await ReadAsync(await admin.GetAsync(terms));
        Assert.Equal(revised.GetInt32(), saved.GetProperty("id").GetInt32());
        Assert.Equal("0000000000", saved.GetProperty("taxId").GetString());
        Assert.Equal(markdown, saved.GetProperty("terms").GetString());
        Assert.Equal(markdown, (await ReadAsync(await admin.GetAsync(terms + "/" + revised.GetInt32()))).GetProperty("terms").GetString());
        Assert.Equal(retired, (await ReadAsync(await admin.GetAsync(terms + "/" + legacy.Id))).GetProperty("terms").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(next + "/publish", null)).StatusCode);
        var revisedId = revised.GetInt32();
        var updated = await templates.SingleAsync(x => x.Id == revisedId);
        var (fresh, _, _) = await SeedPaidAsync("owner@example.com", legacyCropFlex: false, depositRateBps: 4000, pinnedTemplate: updated);
        var freshDossier = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{fresh}/confirm-paid", new ConfirmPaidDossier(1)));
        var freshRequest = freshDossier.GetProperty("installationRequestId").GetInt32();
        var freshGate = await ReadAsync(await admin.GetAsync($"/api/electronic-rentals/assignment/{freshRequest}"));
        next = "/api/electronic-rentals/" + freshGate.GetProperty("contractId").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(next + "/tenant", tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(next + "/tenant/review", new { revision = 1, approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(next + "/publish", null)).StatusCode);
        var nextRental = await ReadAsync(await owner.GetAsync(next));
        var nextDocument = nextRental.GetProperty("document");
        Assert.Equal(0, nextRental.GetProperty("cropFlexVnd").GetInt64());
        Assert.Equal(revised.GetInt32(), nextDocument.GetProperty("termsVersionId").GetInt32());
        var nextPdf = await owner.GetByteArrayAsync(next + "/documents/1");
        Assert.Equal(nextDocument.GetProperty("sha256").GetString(),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(nextPdf)));
        var nextStored = await db.Set<RentalDocument>().AsNoTracking().SingleAsync(x => x.TermsVersionId == revised.GetInt32());
        Assert.DoesNotContain("CropFlex", nextStored.Content);
        AssertTermsBody(nextStored.Content, 20);
        Assert.DoesNotContain("V3.0", nextStored.Content);
        Assert.Contains("Điều 20. Đầu mối trao đổi", nextStored.Content);
        Assert.Equal(165000, nextRental.GetProperty("rentalVnd").GetInt64());
        Assert.Equal(66000, nextRental.GetProperty("depositVnd").GetInt64());
        Assert.Equal(99000, nextRental.GetProperty("balanceVnd").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(next + "/confirm",
            new { version = 1, sha256 = published.GetProperty("sha256").GetString(), agreed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(next + "/confirm",
            new { version = 1, sha256 = nextDocument.GetProperty("sha256").GetString(), agreed = true })).StatusCode);
        if (Environment.GetEnvironmentVariable("SMARTFARM_V3_PDF_OUTPUT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, "SmartFarm-V3.0-Coc-30.pdf"), pdf);
            await File.WriteAllBytesAsync(Path.Combine(output, "SmartFarm-V3.0-Coc-40.pdf"), nextPdf);
            await File.WriteAllBytesAsync(Path.Combine(output, "SmartFarm-V3.0-Xac-nhan-Coc-40.pdf"),
                await owner.GetByteArrayAsync(next + "/documents/1?confirmation=true"));
        }
        Assert.Equal(published.GetProperty("sha256").GetString(),
            (await ReadAsync(await owner.GetAsync(endpoint))).GetProperty("document").GetProperty("sha256").GetString());
        Assert.Equal(HttpStatusCode.Gone, (await admin.PostAsync(terms + "/initialize", null)).StatusCode);
        Assert.Equal(pdf, await owner.GetByteArrayAsync(endpoint + "/documents/1"));
        Assert.Equal(3, (await ReadAsync(await admin.GetAsync(terms + "/history"))).GetArrayLength());

        static void AssertTermsBody(string body, int articleCount)
        {
            var headings = System.Text.RegularExpressions.Regex.Matches(body, @"(?mi)^Điều ([0-9]+)\.");
            Assert.Equal(Enumerable.Range(1, articleCount), headings.Select(x => int.Parse(x.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Contains("TÀI LIỆU MÔ PHỎNG", body);
            Assert.Contains("Mã số thuế: 0000000000", body);
            Assert.DoesNotMatch(@"(?i)\b(backend|admin|api|mf01)\b", body);
        }
    }

    internal static async Task<string> PublishAndSignAsync(HttpClient admin, HttpClient owner, int requestId, HttpClient? outsider = null,
        HttpStatusCode outsiderStatus = HttpStatusCode.Forbidden, bool replaceUnsigned = false, Func<Task>? afterTermsSaved = null)
    {
        var gate = await ReadAsync(await admin.GetAsync($"/api/electronic-rentals/assignment/{requestId}"));
        var endpoint = "/api/electronic-rentals/" + gate.GetProperty("contractId").GetInt32();
        var before = await ReadAsync(await admin.GetAsync(endpoint));
        var pinned = before.GetProperty("pinnedTermsVersionId").GetInt32();
        if (afterTermsSaved is not null) await afterTermsSaved();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(endpoint + "/publish", null)).StatusCode);
        var tenant = new { name = "Nguyễn Văn Kiểm Thử", identityNumber = "000000000001",
            phone = "0900000000", email = "tenant-fixture@example.test", address = "Địa chỉ kiểm thử, Cần Thơ" };
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(endpoint + "/tenant",
            tenant with { identityNumber = "invalid" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(endpoint + "/tenant", tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(endpoint + "/tenant/review",
            new { revision = 1, approve = false, reason = "Check contact address" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(endpoint + "/tenant", tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(endpoint + "/tenant/review",
            new { revision = 2, approve = true })).StatusCode);
        var masked = await ReadAsync(await owner.GetAsync(endpoint + "/tenant"));
        Assert.Equal("••••••••0001", masked.GetProperty("details").GetProperty("identityNumber").GetString());
        if (outsider is not null)
            Assert.Equal(outsiderStatus, (await outsider.GetAsync(endpoint + "/tenant")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(endpoint + "/publish", null)).StatusCode);
        if (replaceUnsigned)
        {
            var old = (await ReadAsync(await owner.GetAsync(endpoint))).GetProperty("document");
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(endpoint + "/revoke",
                new { version = 1, reason = "Correct tenant address" })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(endpoint + "/documents/1")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(endpoint + "/confirm",
                new { version = 1, sha256 = old.GetProperty("sha256").GetString(), agreed = true })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(endpoint + "/tenant",
                tenant with { address = "Địa chỉ đã kiểm tra, Cần Thơ" })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(endpoint + "/tenant/review",
                new { revision = 3, approve = true })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(endpoint + "/publish", null)).StatusCode);
            var next = (await ReadAsync(await owner.GetAsync(endpoint))).GetProperty("document");
            Assert.Equal(2, next.GetProperty("version").GetInt32());
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(endpoint + "/confirm",
                new { version = 2, sha256 = next.GetProperty("sha256").GetString(), agreed = true })).StatusCode);
            return endpoint;
        }
        var row = await ReadAsync(await owner.GetAsync(endpoint));
        var doc = row.GetProperty("document");
        Assert.Equal(pinned, doc.GetProperty("termsVersionId").GetInt32());
        var hash = doc.GetProperty("sha256").GetString();
        var pdf = await owner.GetByteArrayAsync(endpoint + "/documents/1");
        if (Environment.GetEnvironmentVariable("B941_PDF_OUTPUT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, "rental-fixture-" + requestId + ".pdf"), pdf);
        }
        Assert.Equal(hash, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdf)));
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        using var parsed = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(pdf));
        Assert.True(parsed.PageCount > 1);
        Assert.InRange(parsed.Pages[0].Width.Point, 595, 596);
        Assert.InRange(parsed.Pages[0].Height.Point, 841, 843);
        var fonts = parsed.Pages[0].Elements.GetDictionary("/Resources")!.Elements.GetDictionary("/Font")!;
        var unicodeMaps = fonts.Elements.KeyNames.Select(name => fonts.Elements.GetDictionary(name.Value)?
            .Elements.GetDictionary("/ToUnicode")?.Stream?.UnfilteredValue).OfType<byte[]>();
        Assert.Contains(unicodeMaps, map => System.Text.Encoding.ASCII.GetString(map).Contains("1EC7", StringComparison.OrdinalIgnoreCase));
        if (outsider is not null)
        {
            Assert.Equal(outsiderStatus, (await outsider.GetAsync(endpoint + "/documents/1")).StatusCode);
            Assert.Equal(outsiderStatus, (await outsider.PostAsJsonAsync(endpoint + "/confirm",
                new { version = 1, sha256 = hash, agreed = true })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(endpoint + "/confirm", new { version = 0, sha256 = hash, agreed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(endpoint + "/confirm", new { version = 1, sha256 = hash, agreed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(endpoint + "/confirm", new { version = 1, sha256 = hash, agreed = true })).StatusCode);
        Assert.Equal(pdf, await owner.GetByteArrayAsync(endpoint + "/documents/1"));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(endpoint + "/revoke",
            new { version = 1, reason = "Signed documents must remain immutable" })).StatusCode);
        return endpoint;
    }

    [Fact]
    public async Task B124_Admin_request_queue_combines_verified_proposals_and_requests_before_paging()
    {
        var tag = "Queue-" + Guid.NewGuid().ToString("N");
        using var admin = await LoginAsync("admin@example.com");
        using var engineer = await LoginAsync("engineer@example.com");
        var (techId, technician) = await TechnicianAsync(admin);
        using var tech = technician;
        foreach (var route in new[] { "installation-requests", "installation-reports", "installation-acceptances" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync("/api/admin/" + route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/admin/" + route)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/installation-jobs?statusGroup=IN_FLIGHT")).StatusCode);
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/installation-reports")).StatusCode);
        var (valid, _, _) = await SeedPaidAsync(tag + "@example.test");
        var (alsoValid, _, _) = await SeedPaidAsync("alt-" + tag + "@example.test");
        var (unverified, _, _) = await SeedPaidAsync("unverified-" + tag + "@example.test");
        var (blocked, _, _) = await SeedPaidAsync("blocked-" + tag + "@example.test");
        var (unpaid, _, _) = await SeedPaidAsync("unpaid-" + tag + "@example.test");
        var ids = new[] { valid, alsoValid, unverified, blocked, unpaid };
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var leads = db.DeviceProposals.Where(x => ids.Contains(x.Id)).Select(x => x.ConsultationId);
        await db.Consultations.Where(x => leads.Contains(x.Id)).ExecuteUpdateAsync(set => set.SetProperty(x => x.CustomerName, tag));
        await db.Set<PayOsTransaction>().Where(x => x.RentalProposalId == unverified)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.VerifiedAt, (DateTimeOffset?)null));
        await db.Set<PayOsTransaction>().Where(x => x.RentalProposalId == blocked)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "RECONCILIATION_REQUIRED"));
        await db.Set<PayOsTransaction>().Where(x => x.RentalProposalId == unpaid)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "FAILED"));
        async Task<JsonElement> Queue(string filter) => await ReadAsync(await admin.GetAsync(
            "/api/admin/installation-requests?search=" + tag + filter));
        var pending = (await Queue("&status=PENDING")).EnumerateArray().ToArray();
        Assert.Equal(new[] { valid, alsoValid }.Order(), pending.Select(x => x.GetProperty("proposalId").GetInt32()).Order());
        Assert.All(pending, row =>
        {
            Assert.Equal(JsonValueKind.Null, row.GetProperty("requestId").ValueKind);
            Assert.Equal("WAITING_CONFIRMATION", row.GetProperty("status").GetString());
        });
        var path = "/api/installation-dossiers/" + valid + "/confirm-paid";
        var first = await ReadAsync(await admin.PostAsJsonAsync(path, new ConfirmPaidDossier(1)));
        var repeat = await ReadAsync(await admin.PostAsJsonAsync(path, new ConfirmPaidDossier(1)));
        var requestId = first.GetProperty("installationRequestId").GetInt32();
        Assert.Equal(requestId, repeat.GetProperty("installationRequestId").GetInt32());
        Assert.Equal(1, await db.InstallationRequests.CountAsync(x => x.ProposalId == valid));
        var newOwner = await db.InstallationRequests.Where(x => x.Id == requestId).Select(x => x.Owner).SingleAsync();
        Assert.Equal((tag + "@example.test").ToLowerInvariant(), newOwner.Email);
        var mailbox = await factory.DeliverPendingEmailAsync();
        await factory.DeliverPendingEmailAsync();
        var mail = Assert.Single(mailbox.Messages, x => x.Recipient == newOwner.Email && x.Subject == "Bổ sung thông tin bên thuê");
        Assert.Contains("/app/rental-contracts/electronic/", mail.Body);
        var notification = await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == mail.NotificationId);
        Assert.Equal(newOwner.Id, notification.UserId);
        Assert.Equal(NotificationStatus.SENT, notification.Status);
        Assert.NotNull(notification.SentAt);
        var farmId = await db.InstallationRequests.Where(x => x.Id == requestId).Select(x => x.FarmId).SingleAsync();
        Assert.Equal(1, await db.Zones.CountAsync(x => x.FarmId == farmId));
        var page1 = Assert.Single((await Queue("&status=PENDING&pageSize=1&page=1")).EnumerateArray());
        var page2 = Assert.Single((await Queue("&status=PENDING&pageSize=1&page=2")).EnumerateArray());
        var all = new[] { page1, page2 };
        Assert.Single(all, x => x.GetProperty("requestId").ValueKind == JsonValueKind.Number &&
            x.GetProperty("requestId").GetInt32() == requestId && x.GetProperty("jobStatus").GetString() == "WAITING_CONTRACT_SIGNATURE");
        Assert.Single(all, x => x.GetProperty("requestId").ValueKind == JsonValueKind.Null && x.GetProperty("proposalId").GetInt32() == alsoValid);
        Assert.Empty((await Queue("&status=ASSIGNED")).EnumerateArray());
        var old = await ReadAsync(await admin.GetAsync("/api/installation-requests?search=" + tag + "&status=WAITING_CONTRACT_SIGNATURE"));
        Assert.Equal(requestId, Assert.Single(old.EnumerateArray()).GetProperty("id").GetInt32());

        var now = DateTimeOffset.UtcNow;
        var legacyJob = new InstallationJob
        {
            InstallationRequestId = requestId, TechnicianId = techId, Status = InstallationJobStatus.OWNER_CONFIRMED,
            ScheduledAt = now, ScheduledEndAt = now.AddHours(1), CreatedAt = now
        };
        var legacyReport = new InstallationReport { Job = legacyJob, TechnicianId = techId, Revision = 1, ConfirmedAt = now, CreatedAt = now };
        db.InstallationReports.Add(legacyReport);
        await db.SaveChangesAsync();
        var metadata = await ReadAsync(await admin.GetAsync($"/api/admin/installation-reports/{legacyJob.Id}/{legacyReport.Id}"));
        Assert.Equal(JsonValueKind.Null, metadata.GetProperty("tripId").ValueKind);
        Assert.Equal(JsonValueKind.String, metadata.GetProperty("confirmedAt").ValueKind);
        Assert.Equal(legacyReport.Id, (await ReadAsync(await admin.GetAsync(
            $"/api/installation-jobs/{legacyJob.Id}/reports/{legacyReport.Id}"))).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Paid_dossier_is_idempotent_and_technician_response_scopes_work_and_releases_calendar()
    {
        var prospectiveEmail = $"b072-owner-{Guid.NewGuid():N}@example.test";
        var (proposalId, zoneId, holdId) = await SeedPaidAsync(prospectiveEmail);
        using var routedHost = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<ISiteVisitRoutingClient, AsymmetricRouting>()));
        using var admin = await LoginAsync("admin@example.com", routedHost.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        }));
        using var engineer = await LoginAsync("engineer@example.com");
        var (techId, tech) = await TechnicianAsync(admin);
        var (_, outsider) = await TechnicianAsync(admin);
        using var assigned = tech;
        using var other = outsider;
        var dossier = $"/api/installation-dossiers/{proposalId}";
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync(dossier + "/paid")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await assigned.GetAsync(dossier + "/paid")).StatusCode);
        var view = await ReadAsync(await admin.GetAsync(dossier + "/paid"));
        Assert.Equal("WAITING_CONFIRMATION", view.GetProperty("status").GetString());
        Assert.Equal(66000, view.GetProperty("payment").GetProperty("amountPaidVnd").GetInt64());
        var legacy = new DossierSubmissionRequest(1, "Chứng từ thử",
            [new("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=")],
            new("Khách B07", prospectiveEmail));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(dossier + "/submit", legacy)).StatusCode);
        var input = new ConfirmPaidDossier(1);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(dossier + "/confirm-paid",
            new { expectedRevision = 1, farmId = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(dossier + "/confirm-paid",
            new { expectedRevision = 1, zones = new[] { new { surveyZoneId = zoneId, zoneId = 1 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(dossier + "/confirm-paid", input)).StatusCode);
        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => admin.PostAsJsonAsync(dossier + "/confirm-paid", input)));
        var requestIds = await Task.WhenAll(attempts.Select(ReadAsync));
        var requestId = requestIds[0].GetProperty("installationRequestId").GetInt32();
        Assert.Equal(requestId, requestIds[1].GetProperty("installationRequestId").GetInt32());
        Assert.Equal("CONFIRMED", (await ReadAsync(await admin.GetAsync(dossier + "/paid"))).GetProperty("status").GetString());
        Assert.True((await ReadAsync(await admin.GetAsync($"/api/installation-requests/{requestId}"))).GetProperty("requiresAcceptance").GetBoolean());

        var vietnam = TimeSpan.FromHours(7);
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(vietnam).Date.AddDays(1).AddHours(10), vietnam);
        var officeCode = await SeedOfficeAsync();
        var trip = new InstallationTripRequest(officeCode, start, 15, 60);
        var earliest = start.AddMinutes(-35);
        var expectedReturn = start.AddMinutes(85);
        var previewPath = $"/api/installation-requests/{requestId}/trip-preview";
        var jobsPath = $"/api/installation-requests/{requestId}/jobs";
        Assert.Equal(HttpStatusCode.Forbidden, (await assigned.PostAsJsonAsync(previewPath, trip)).StatusCode);
        var plan = (await ReadAsync(await admin.PostAsJsonAsync(previewPath, trip))).Deserialize<InstallationTripPlan>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(1200, plan.OutboundSeconds);
        Assert.Equal(1500, plan.ReturnSeconds);
        Assert.Equal(earliest, plan.EarliestDepartureAt);
        Assert.Equal(start.AddMinutes(-20), plan.LatestDepartureAt);
        Assert.Equal(start.AddHours(1), plan.ExpectedCompletionAt);
        Assert.Equal(expectedReturn, plan.ExpectedReturnAt);
        var legacyAssignment = new JobAssignmentRequest(techId, start, "Thông tin thi công");
        var mailbox = await factory.DeliverPendingEmailAsync();
        var welcome = Assert.Single(mailbox.Messages, mail => mail.Recipient == prospectiveEmail &&
            mail.Subject == "Chào mừng bạn đến với SmartFarm");
        using (var reset = await admin.PostAsJsonAsync("/api/auth/reset-password",
            new { token = AccountProvisioningTests.SetupToken(welcome), newPassword = "Test-password-123!" }))
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        using var newOwner = await LoginAsync(prospectiveEmail);
        await PublishAndSignAsync(admin, newOwner, requestId);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync(jobsPath, legacyAssignment)).StatusCode);
        var assignment = legacyAssignment with { Trip = trip };
        var job = await ReadAsync(await admin.PostAsJsonAsync(jobsPath, assignment));
        var jobId = job.GetProperty("id").GetInt32();
        Assert.Equal("PENDING_ACCEPTANCE", job.GetProperty("status").GetString());
        Assert.InRange(job.GetProperty("acceptanceDeadlineAt").GetDateTimeOffset(),
            DateTimeOffset.UtcNow.AddHours(5).AddMinutes(-2), DateTimeOffset.UtcNow.AddHours(5));
        var route = $"/api/installation-jobs/{jobId}";
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(route + "/assignment-response", new JobResponseRequest(1, true, null))).StatusCode);
        var details = await ReadAsync(await assigned.GetAsync(route));
        Assert.Equal(prospectiveEmail, details.GetProperty("survey").GetProperty("email").GetString());
        Assert.Equal(prospectiveEmail, (await ReadAsync(await admin.GetAsync(route))).GetProperty("survey").GetProperty("email").GetString());
        Assert.Equal("Mít", details.GetProperty("survey").GetProperty("zones")[0].GetProperty("crop").GetString());
        Assert.DoesNotContain("monthlyRentVnd", details.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cropFlex", details.GetRawText(), StringComparison.OrdinalIgnoreCase);

        async Task<bool> FreeAsync(DateTimeOffset? from = null, DateTimeOffset? to = null) =>
            (await ReadAsync(await admin.GetAsync($"/api/operations/available-technicians?from={Uri.EscapeDataString((from ?? earliest).ToString("O"))}&to={Uri.EscapeDataString((to ?? expectedReturn).ToString("O"))}&installationTrip=true")))
            .GetProperty("technicians").EnumerateArray()
            .Any(x => x.GetProperty("id").GetInt32() == techId);
        Assert.False(await FreeAsync());
        Assert.False(await FreeAsync(expectedReturn.AddMinutes(-5), expectedReturn));
        Assert.False(await FreeAsync(expectedReturn, expectedReturn.AddMinutes(10)));
        Assert.True(await FreeAsync(expectedReturn.AddDays(1), expectedReturn.AddDays(1).AddMinutes(10)));
        var calendar = await ReadAsync(await assigned.GetAsync($"/api/operations/calendar?from={Uri.EscapeDataString(earliest.ToString("O"))}&to={Uri.EscapeDataString(earliest.AddMinutes(5).ToString("O"))}"));
        Assert.Contains(calendar.GetProperty("installations").EnumerateArray(), x => x.GetProperty("id").GetInt32() == jobId);
        var (oldFarm, ownerBefore) = await SeedExistingFarmAsync();
        var (secondProposal, secondZone, _) = await SeedPaidAsync("owner@example.com", oldFarm, ownerBefore);
        var beforeOwnerMail = mailbox.Messages.Count(x => x.Recipient == "owner@example.com" && x.Subject == "Bổ sung thông tin bên thuê");
        var second = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{secondProposal}/confirm-paid",
            input));
        var secondId = second.GetProperty("installationRequestId").GetInt32();
        using var existingOwner = await LoginAsync("owner@example.com");
        await factory.DeliverPendingEmailAsync();
        Assert.DoesNotContain(mailbox.Messages, x => x.Recipient == "owner@example.com" && x.Subject == "Chào mừng bạn đến với SmartFarm");
        Assert.Equal(beforeOwnerMail + 1, mailbox.Messages.Count(x => x.Recipient == "owner@example.com" && x.Subject == "Bổ sung thông tin bên thuê"));
        await PublishAndSignAsync(admin, existingOwner, secondId);
        var overlapsOnlyInTravel = start.AddHours(1).AddMinutes(40);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(
            $"/api/installation-requests/{secondId}/jobs",
            assignment with { ScheduledAt = overlapsOnlyInTravel, Trip = trip with { AppointmentAt = overlapsOnlyInTravel } })).StatusCode);
        var adjacent = expectedReturn.AddMinutes(35);
        using var sameDay = await admin.PostAsJsonAsync($"/api/installation-requests/{secondId}/jobs",
            assignment with { ScheduledAt = adjacent, Trip = trip with { AppointmentAt = adjacent } });
        Assert.Equal(HttpStatusCode.Conflict, sameDay.StatusCode);
        Assert.Contains("trong ngày", (await sameDay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        adjacent = adjacent.AddDays(1);
        var adjacentJob = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-requests/{secondId}/jobs",
            assignment with { ScheduledAt = adjacent, Trip = trip with { AppointmentAt = adjacent } }));
        Assert.Equal("PENDING_ACCEPTANCE", adjacentJob.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await assigned.PostAsJsonAsync(route + "/assignment-response", new JobResponseRequest(1, false, ""))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await assigned.PostAsJsonAsync(route + "/assignment-response", new JobResponseRequest(1, false, "Không thể tham gia"))).StatusCode);
        Assert.True(await FreeAsync());
        Assert.Equal("DECLINED", (await ReadAsync(await admin.GetAsync(route))).GetProperty("status").GetString());
        Assert.Contains((await ReadAsync(await admin.GetAsync("/api/installation-jobs?statusGroup=NEEDS_ACTION&search=" + jobId)))
            .EnumerateArray(), row => row.GetProperty("id").GetInt32() == jobId);
        Assert.Contains((await ReadAsync(await admin.GetAsync("/api/installation-jobs?status=DECLINED&search=" + jobId)))
            .EnumerateArray(), row => row.GetProperty("id").GetInt32() == jobId);

        var reassigned = await ReadAsync(await admin.PostAsJsonAsync(route + "/assignment", assignment with { ExpectedRevision = 2 }));
        var revision = reassigned.GetProperty("revision").GetInt32();
        await using (var clockScope = factory.Services.CreateAsyncScope())
        {
            var jobs = clockScope.ServiceProvider.GetRequiredService<IInstallationJobRepository>();
            await jobs.ExpireAssignmentsAsync(earliest.AddSeconds(1).ToUniversalTime(), default);
        }
        Assert.True(await FreeAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await assigned.PostAsJsonAsync(route + "/assignment-response", new JobResponseRequest(revision, true, null))).StatusCode);
        var expired = await ReadAsync(await admin.GetAsync(route));
        Assert.Equal("ACCEPTANCE_EXPIRED", expired.GetProperty("status").GetString());
        var fresh = await ReadAsync(await admin.PostAsJsonAsync(route + "/assignment", assignment with { ExpectedRevision = expired.GetProperty("revision").GetInt32() }));
        revision = fresh.GetProperty("revision").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await assigned.PostAsJsonAsync(route + "/assignment-response", new JobResponseRequest(revision, true, null))).StatusCode);
        var accepted = await ReadAsync(await assigned.GetAsync(route));
        Assert.Equal("ACCEPTED", accepted.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await assigned.PostAsJsonAsync(route + "/start", new JobStartRequest(accepted.GetProperty("revision").GetInt32()))).StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Set<InstallationRequest>().Include(x => x.Farm).Include(x => x.Owner).SingleAsync(x => x.Id == requestId);
        Assert.False(row.Farm.IsActive);
        Assert.Equal(prospectiveEmail, row.Owner.Email);
        var reused = await db.Set<InstallationRequest>().SingleAsync(x => x.Id == secondId);
        Assert.Equal(ownerBefore, reused.OwnerId);
        Assert.NotEqual(oldFarm, reused.FarmId);
        Assert.Equal("Địa chỉ cũ", await db.Farms.Where(x => x.Id == oldFarm).Select(x => x.Description).SingleAsync());
        var oldZoneId = await db.Zones.Where(x => x.FarmId == oldFarm && x.Description == "Dữ liệu cũ").Select(x => x.Id).SingleAsync();
        Assert.NotEqual(oldZoneId, JsonSerializer.Deserialize<Dictionary<int, int>>(reused.SurveyZoneLinksJson!)![secondZone]);
        Assert.Equal(1, await db.Users.CountAsync(x => x.Email == prospectiveEmail));
        var zoneMap = JsonSerializer.Deserialize<Dictionary<int, int>>(row.SurveyZoneLinksJson!)!;
        Assert.Equal(await db.Zones.Where(z => z.FarmId == row.FarmId).Select(z => z.Id).SingleAsync(), zoneMap[zoneId]);
        Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
        Assert.Equal(1, await db.Set<RentalStockHold>().CountAsync(x => x.DeviceProposalId == proposalId));
        Assert.Equal(1, await db.Set<RentalStockHoldLine>().Where(x => x.HoldId == holdId).Select(x => x.Quantity).SingleAsync());
        Assert.False(await db.Set<InstallationDeviceAllocation>().AnyAsync(x => x.JobId == jobId));
    }

    [Fact]
    public async Task B911_calendar_serializes_parallel_assignments_and_warns_once_per_affected_job()
    {
        using var admin = await LoginAsync("admin@example.com");
        var (techId, technician) = await TechnicianAsync(admin);
        var (otherTechId, otherTechnician) = await TechnicianAsync(admin);
        using var tech = technician;
        using var other = otherTechnician;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync(u => u.Email == "owner@example.com");
        var engineer = await db.Users.SingleAsync(u => u.Email == "engineer@example.com");
        var farm = new Farm { Name = "Calendar fixture", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        var lead = new Consultation { CustomerName = "Calendar fixture", Email = owner.Email, FarmId = null,
            OwnerId = owner.Id, EngineerId = engineer.Id, CreatedAt = DateTimeOffset.UtcNow };
        var survey = new FarmSurvey { Consultation = lead, EngineerId = engineer.Id, FarmName = farm.Name,
            FarmLocation = "Cần Thơ", CreatedAt = DateTimeOffset.UtcNow, Revision = 1 };
        var requests = Enumerable.Range(1, 6).Select(revision => new InstallationRequest
        {
            Farm = farm, OwnerId = owner.Id, SubmittedByUserId = owner.Id, SubmittedAt = DateTimeOffset.UtcNow,
            Status = InstallationRequestStatus.APPROVED,
            Proposal = new DeviceProposal { Consultation = lead, Survey = survey, CreatedByUserId = engineer.Id,
                CreatedAt = DateTimeOffset.UtcNow, Revision = revision, Status = ProposalStatus.DEPOSIT_CONFIRMED }
        }).ToArray();
        db.AddRange(requests);
        await db.SaveChangesAsync();

        var zone = TimeSpan.FromHours(7);
        var day = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(zone).Date.AddDays(3), zone).ToUniversalTime();
        var race = await Task.WhenAll(requests.Take(2).Select((request, index) =>
            admin.PostAsJsonAsync($"/api/installation-requests/{request.Id}/jobs",
                new JobAssignmentRequest(techId, day.AddHours(9 + index * 6), "Calendar fixture"))));
        Assert.Single(race, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(race, response => response.StatusCode == HttpStatusCode.Conflict);
        var first = await db.InstallationJobs.AsNoTracking().SingleAsync(j => j.TechnicianId == techId);
        db.AddRange(new InstallationTrip { JobId = first.Id, TechnicianId = techId, Number = 1, PlanJson = "{}",
                DepartedAt = day.AddHours(9) },
            new InstallationJob { InstallationRequest = requests[2], TechnicianId = otherTechId, ScheduledAt = day,
                ScheduledEndAt = day.AddHours(2), Status = InstallationJobStatus.IN_PROGRESS, CreatedAt = day.AddDays(-2) });
        await db.SaveChangesAsync();
        var noConflictJob = await db.InstallationJobs.SingleAsync(j => j.TechnicianId == otherTechId);
        db.Add(new InstallationTrip { JobId = noConflictJob.Id, TechnicianId = otherTechId, Number = 1, PlanJson = "{}",
            DepartedAt = day.AddHours(9) });
        var bookings = requests.Skip(3).Take(2).Select((request, index) => new InstallationJob
        {
            InstallationRequest = request, TechnicianId = techId, ScheduledAt = day.AddDays(1 + index).AddHours(9),
            ScheduledEndAt = day.AddDays(1 + index).AddHours(11), Status = InstallationJobStatus.ASSIGNED, CreatedAt = day.AddDays(-2)
        }).ToArray();
        db.AddRange(bookings);
        await db.SaveChangesAsync();
        using var stillAway = await admin.PostAsJsonAsync($"/api/installation-requests/{requests[5].Id}/jobs",
            new JobAssignmentRequest(techId, day.AddDays(2).AddHours(10), "Calendar fixture"));
        Assert.Equal(HttpStatusCode.Conflict, stillAway.StatusCode);
        Assert.Contains("chưa xác nhận về HQ", (await stillAway.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());

        var adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        var checkAt = day.AddDays(1).AddMinutes(1);
        async Task RunWorkerAsync()
        {
            await using var worker = factory.Services.CreateAsyncScope();
            await worker.ServiceProvider.GetRequiredService<IInstallationFieldRepository>().WarnOverrunsAsync(checkAt, default);
        }
        await Task.WhenAll(RunWorkerAsync(), RunWorkerAsync());
        await RunWorkerAsync();
        Assert.Equal($"/app/installation-jobs/{bookings[0].Id}", await db.Notifications.AsNoTracking()
            .Where(n => n.Subject!.StartsWith("Công tác qua đêm") && n.UserId == adminId && n.Channel == NotificationChannel.WEB)
            .Select(n => n.NavigationPath).SingleAsync());
        checkAt = checkAt.AddDays(1);
        await RunWorkerAsync();
        var notices = await db.Notifications.AsNoTracking().Where(n => n.Subject!.StartsWith("Công tác qua đêm") &&
            n.UserId == adminId && n.Channel == NotificationChannel.WEB).ToArrayAsync();
        Assert.Equal(bookings.Select(j => $"/app/installation-jobs/{j.Id}").Order(), notices.Select(n => n.NavigationPath).Order());
        Assert.All(notices, notice => Assert.Contains($"lắp đặt #{first.Id}", notice.Message));
        Assert.Null(await db.Set<InstallationTrip>().Where(t => t.JobId == first.Id).Select(t => t.ReturnedAt).SingleAsync());
        var bookingIds = bookings.Select(b => b.Id).ToArray();
        Assert.Equal(2, await db.InstallationJobs.CountAsync(j => bookingIds.Contains(j.Id) && j.Status == InstallationJobStatus.ASSIGNED));
    }

    private async Task<(int ProposalId, int ZoneId, int HoldId)> SeedPaidAsync(string email, int? farmId = null, int? ownerId = null,
        ApiFactory? source = null, bool prepaid = false, int months = 3, (string Name, long CropFlex, bool SharedFarm)? depositCase = null,
        bool legacyCropFlex = true, int depositRateBps = 3000, RentalTermsVersion? pinnedTemplate = null)
    {
        var now = DateTimeOffset.UtcNow;
        var key = Guid.NewGuid();
        await using var scope = (source ?? factory).Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        var engineerId = await db.Users.Where(x => x.Email == "engineer@example.com").Select(x => x.Id).SingleAsync();
        var lead = new Consultation { CustomerName = "Khách B07", Email = email, Phone = "0901234567", FarmLocation = "Cần Thơ",
            ServiceNeed = "Thuê thiết bị", Content = "B07.test", Status = ConsultationStatus.IN_PROGRESS, CreatedAt = now, EngineerId = engineerId,
            FarmId = farmId, OwnerId = ownerId };
        var zone = new SurveyZone { Name = "Zone khảo sát", Crop = "Mít" };
        var survey = new FarmSurvey { Consultation = lead, EngineerId = engineerId, Revision = 1,
            FarmName = "Nông trại B07", FarmLocation = "Cần Thơ", CreatedAt = now, Zones = [zone] };
        db.Add(survey);
        await db.SaveChangesAsync();
        var report = new OnlineConsultationReport { ConsultationId = lead.Id, EngineerId = engineerId, ReviewerId = adminId,
            Revision = 1, Version = 1, Status = OnlineReportStatus.Approved, CreatedAt = now,
            ContentJson = JsonSerializer.Serialize(new { farmName = survey.FarmName, address = survey.FarmLocation,
                latitude = 10, longitude = 106, areaUnit = "ha", zones = new[] { new { key, name = zone.Name, crop = "Mít", power = "GRID" } } }) };
        db.Add(report);
        await db.SaveChangesAsync();
        var rentalAmount = 55000 * months;
        var package = legacyCropFlex
            ? new ZoneCropFlexSnapshot("STANDARD", null, null, 1000, 3000, 1, rentalAmount, 16500, 49500, rentalAmount + 16500)
            : null;
        var proposal = new DeviceProposal { ConsultationId = lead.Id, SurveyId = survey.Id, SourceReportId = report.Id,
            SourceReportRevision = 1, CreatedByUserId = engineerId, CreatedAt = now, Revision = 1,
            Status = ProposalStatus.DEPOSIT_CONFIRMED, DepositConfirmedAt = now, RequestedInstallationAt = now.AddDays(1),
            ApprovedRentalZonesJson = JsonSerializer.Serialize(new[] { new ApprovedRentalZone(key, zone.Id, zone.Name,
                months, 55000, rentalAmount, package,
                [new ApprovedRentalDevice(new(1, 1, "Trong vườn", "Cảm biến", MonthlyRentVnd: 55000, Sku: "DHT11"), rentalAmount)]) },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Lines = [new ProposalLine { SurveyZoneId = zone.Id, DeviceType = "Cảm biến", InstallationLocation = "Trong vườn", Quantity = 1 }] };
        db.Add(proposal);
        await db.SaveChangesAsync();
        var type = new InventoryDeviceType { Title = "Cảm biến fixture", Sku = "B07-" + Guid.NewGuid().ToString("N")[..12] };
        db.Add(type);
        await db.SaveChangesAsync();
        if (depositCase is { } scenario)
        {
            var farmType = new InventoryDeviceType { Title = "Shared fixture device", Sku = type.Sku + "-F" };
            var secondKey = Guid.NewGuid();
            var secondZone = new SurveyZone { Name = "Zone B", Crop = "Mít" };
            survey.Zones.Add(secondZone);
            db.Add(farmType);
            await db.SaveChangesAsync();
            db.Add(new StockImport
            {
                ActorId = adminId,
                CreatedAt = now,
                Devices =
                [
                    new() { ProductId = type.Id, DeviceCode = type.Sku!, Status = InventoryDeviceStatus.Available },
                    new() { ProductId = type.Id, DeviceCode = type.Sku + "-2", Status = InventoryDeviceStatus.Available },
                    new() { ProductId = farmType.Id, DeviceCode = farmType.Sku!, Status = InventoryDeviceStatus.Available }
                ]
            });
            proposal.Status = ProposalStatus.WAITING_DEPOSIT;
            proposal.DepositConfirmedAt = null;
            proposal.PlanConfirmedAt = now;
            proposal.PlanConfirmedByUserId = adminId;
            proposal.RentalMonths = 4;
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var zoneRent = scenario.SharedFarm ? 4000000 : 11145000;
            ZoneCropFlexSnapshot? flex = scenario.CropFlex == 0 ? null : new("STANDARD", null, null, 1000, 3000, 1,
                zoneRent, scenario.CropFlex, 1500000, zoneRent + scenario.CropFlex);
            var zoneDevice = new OnlineReportDeviceRecommendation(null, 1, "Trong vườn", "Cảm biến",
                MonthlyRentVnd: zoneRent / 4, Sku: type.Sku, InventoryDeviceTypeId: type.Id);
            var farmDevice = new OnlineReportDeviceRecommendation(null, 1, "Tại Farm", "Thiết bị dùng chung",
                MonthlyRentVnd: 500000, Sku: farmType.Sku, InventoryDeviceTypeId: farmType.Id);
            var content = JsonSerializer.Deserialize<OnlineReportContent>(report.ContentJson, json)!;
            report.ContentJson = JsonSerializer.Serialize(content with
            {
                Zones = [content.Zones[0], content.Zones[0] with { Key = secondKey, Name = secondZone.Name }]
            }, json);
            proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(new[]
            {
                new ApprovedRentalZone(key, zone.Id, zone.Name, 4, zoneRent / 4, zoneRent, flex, [new(zoneDevice, zoneRent)]),
                new ApprovedRentalZone(secondKey, secondZone.Id, secondZone.Name, 4, zoneRent / 4, zoneRent, null, [new(zoneDevice, zoneRent)])
            }, json);
            if (scenario.SharedFarm)
                proposal.ApprovedRentalFarmJson = JsonSerializer.Serialize(new ApprovedRentalFarm(4, 500000, 2000000,
                [new(farmDevice, 2000000)]), json);
            lead.CustomerName = "Khách phương án " + scenario.Name;
            await db.SaveChangesAsync();
            return (proposal.Id, zone.Id, 0);
        }
        var hold = new RentalStockHold { DeviceProposalId = proposal.Id, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now,
            ConfirmedAt = now, Lines = [new() { InventoryDeviceTypeId = type.Id, Sku = type.Sku, Quantity = 1 }] };
        var rent = 55000 * months;
        var rate = prepaid ? 10000 : depositRateBps;
        var deposit = (long)decimal.Round(rent * (decimal)rate / 10000, 0, MidpointRounding.AwayFromZero);
        var packageFee = package?.EnrollmentFeeVnd ?? 0;
        var initial = deposit + packageFee;
        var pinned = pinnedTemplate ?? await RentalTemplateFixture.AddAsync(db, adminId, rate);
        db.Add(new RentalDeposit { Hold = hold, PolicyVersionId = pinned.DepositPolicyVersionId!.Value,
            TermsVersionId = pinned.Id, RateBps = rate, RentalVnd = rent,
            DepositVnd = deposit, CropFlexFeeVnd = packageFee, InitialPaymentVnd = initial, RemainingVnd = rent - deposit, CreatedAt = now });
        await db.SaveChangesAsync();
        db.Add(new PayOsTransaction { OrderCode = now.ToUnixTimeMilliseconds() * 1000 + proposal.Id, PaymentType = "RENTAL_DEPOSIT", RentalProposalId = proposal.Id,
            RentalStockHoldId = hold.Id, AmountVnd = initial, ProviderAmountVnd = initial, Status = "SUCCEEDED", PaidAt = now,
            VerifiedAt = now, CreatedAt = now, ExpiresAt = now.AddHours(48), CreatedBy = adminId });
        await db.SaveChangesAsync();
        return (proposal.Id, zone.Id, hold.Id);
    }

    private async Task<(int Id, HttpClient Client)> TechnicianAsync(HttpClient admin, HttpClient? loginClient = null)
    {
        var email = $"b072-tech-{Guid.NewGuid():N}@example.test";
        var account = await ReadAsync(await factory.CreateFixtureUserAsync(admin, new
        {
            email, fullName = "Kỹ thuật viên B07", password = "Test-password-123!", roles = new[] { "Technician" }
        }));
        return (account.GetProperty("id").GetInt32(), await LoginAsync(email, loginClient));
    }

    private async Task<string> SeedOfficeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var office = new SiteVisitOfficeLocation { Name = "Trụ sở B07", Latitude = 10, Longitude = 105, MapsUrl = "https://maps.google.com" };
        db.Add(office);
        await db.SaveChangesAsync();
        return $"SITE_OFFICE_{office.Id}";
    }

    private async Task<(int FarmId, int OwnerId)> SeedExistingFarmAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ownerId = await db.Users.Where(x => x.Email == "owner@example.com").Select(x => x.Id).SingleAsync();
        var farm = new Farm { Name = "Nông trại B07", Description = "Địa chỉ cũ", CreatedAt = DateTimeOffset.UtcNow };
        db.Add(new UserFarm { UserId = ownerId, Farm = farm, CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new Zone { Farm = farm, Name = "Zone khảo sát", Description = "Dữ liệu cũ", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return (farm.Id, ownerId);
    }

    internal sealed class AsymmetricRouting : ISiteVisitRoutingClient
    {
        public bool Fail { get; set; }

        public Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct) =>
            Fail ? throw new BusinessRuleException("Không thể tính tuyến đường thử.") :
                Task.FromResult(new SiteVisitRoute(20000, origin.Longitude < destination.Longitude ? 1200 : 1500));
    }

    private async Task<HttpClient> LoginAsync(string email, HttpClient? client = null)
    {
        client ??= factory.CreateApiClient();
        var response = await ReadAsync(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath}: HTTP {(int)response.StatusCode}; {content}");
        using var json = JsonDocument.Parse(content);
        return json.RootElement.GetProperty("data").Clone();
    }
}

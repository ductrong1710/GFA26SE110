using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class PaidInstallationWorkflowTests(ApiFactory factory)
{
    [Fact]

    public async Task B12_Migration_preserves_existing_schema_85_rows()
    {
        await using var disposable = new ApiFactory { InitialMigration = "20261130204957_ElectronicRentalAgreement" };
        await disposable.InitializeAsync();
        await using var scope = disposable.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(85, (await db.Database.GetAppliedMigrationsAsync()).Count());
        var before = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        var admin = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        db.Add(new RentalTermsVersion { Company = "AgriSky fixture", AuthorId = admin, CreatedAt = DateTimeOffset.UtcNow, Terms = "Phiên bản 1" });
        await db.SaveChangesAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261130220235_RentalEquipmentSupplements");
        Assert.Equal(86, (await db.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Equal(before, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Equal("AgriSky fixture", await db.Set<RentalTermsVersion>().Select(x => x.Company).SingleAsync());
        Assert.Empty(await db.Set<RentalSupplement>().ToArrayAsync());
    }

    [Fact]
    public async Task Upgrades_schema_80_on_disposable_postgres()
    {
        await using var before = new ApiFactory { InitialMigration = "20261130092312_RentalAdjustments", SeedAccounts = false };
        await before.InitializeAsync();
        await using var scope = before.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(80, (await db.Database.GetAppliedMigrationsAsync()).Count());
        await db.GetService<IMigrator>().MigrateAsync("20261130160345_InstallationDossierAcceptance");
        Assert.Equal(81, (await db.Database.GetAppliedMigrationsAsync()).Count());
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
        Assert.Equal(82, (await db.Database.GetAppliedMigrationsAsync()).Count());
        var users = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.NotEmpty(users);
        await db.GetService<IMigrator>().MigrateAsync("20261130195422_InstallationFieldWork");
        Assert.Equal(83, (await db.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Equal(users, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Empty(await db.Set<InstallationTrip>().ToArrayAsync());
    }

    [Fact]
    public Task B09_scopes_field_work_keeps_calendar_locked_and_reserves_replacement() => RunFieldWorkflowAsync(false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task B11_owner_signs_before_installation_and_activates_after_acceptance(bool prepaid) => RunFieldWorkflowAsync(true, prepaid);

    [Fact]
    public async Task B10_upgrades_schema_83_on_disposable_postgres()
    {
        await using var before = new ApiFactory { InitialMigration = "20261130195422_InstallationFieldWork" };
        await before.InitializeAsync();
        await using var scope = before.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(83, (await db.Database.GetAppliedMigrationsAsync()).Count());
        var users = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.NotEmpty(users);
        await db.GetService<IMigrator>().MigrateAsync("20261130201905_InstallationCustomerAcceptance");
        Assert.Equal(84, (await db.Database.GetAppliedMigrationsAsync()).Count());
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
        Assert.Equal(84, (await db.Database.GetAppliedMigrationsAsync()).Count());
        await migrator.MigrateAsync("20261130204957_ElectronicRentalAgreement");
        await migrator.MigrateAsync("20261130204957_ElectronicRentalAgreement");
        Assert.Equal(85, (await db.Database.GetAppliedMigrationsAsync()).Count());
        var contract = await db.Set<ElectronicRental>().SingleAsync(x => x.ProposalId == proposalId);
        Assert.Equal(paymentId, contract.DepositTransactionId);
        Assert.Equal(115500, contract.BalanceVnd);
        Assert.Equal(16500, contract.CropFlexVnd);
        Assert.Null(contract.RequestId);
        Assert.Empty(await db.Set<RentalDocument>().ToArrayAsync());
        Assert.Equal("SUCCEEDED", await db.Set<PayOsTransaction>().Where(x => x.Id == paymentId).Select(x => x.Status).SingleAsync());
        Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
    }

    [Fact]
    public async Task B11_Verified_deposit_creates_one_preinstallation_contract_without_a_farm()
    {
        var (proposalId, _, holdId) = await SeedPaidAsync("owner@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Set<PayOsTransaction>().SingleAsync(x => x.RentalProposalId == proposalId);
        var proposal = await db.DeviceProposals.SingleAsync(x => x.Id == proposalId);
        var hold = await db.Set<RentalStockHold>().SingleAsync(x => x.Id == holdId);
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
        Assert.Null(contract.RequestId);
        Assert.Null(contract.RentalContractId);
        Assert.Equal(row.Id, contract.DepositTransactionId);
        Assert.Equal(115500, contract.BalanceVnd);
        Assert.Equal(16500, contract.CropFlexVnd);
        Assert.Equal(RentalStockHoldStatus.Confirmed, hold.Status);
        Assert.False(await db.InstallationRequests.AnyAsync(x => x.ProposalId == proposalId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task B12_Uses_existing_zone_and_publishes_only_after_rent_payment(bool zeroService) =>
        RunFieldWorkflowAsync(true, true, true, zeroService);

    [Theory]
    [InlineData("late-payment")]
    [InlineData("expired-zone")]
    public Task B12_Stops_activation_when_paid_at_the_wrong_time(string edge) =>
        RunFieldWorkflowAsync(true, true, true, false, edge);

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset? FixedUtcNow { get; set; }
        public override DateTimeOffset GetUtcNow() => FixedUtcNow ?? DateTimeOffset.UtcNow;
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
    public Task B133_equipment_supplement_does_not_create_a_new_survey_checklist() =>
        RunFieldWorkflowAsync(true, prepaid: true, supplement: true);

    private async Task RunFieldWorkflowAsync(bool customerAcceptance, bool prepaid = false, bool supplement = false, bool zeroService = false,
        string? edge = null, bool expansion = false)
    {
        var code = Guid.NewGuid().ToString("N");
        const string ownerEmail = "owner@example.com";
        var (proposalId, zoneId, holdId) = await SeedPaidAsync(ownerEmail, prepaid: prepaid, months: prepaid ? 9 : 3);
        var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider();
        var clock = new TestClock();
        using var routed = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<ISiteVisitRoutingClient, AsymmetricRouting>();
            services.AddSingleton<IPayOsClient>(provider);
            if (edge is not null) services.AddSingleton<TimeProvider>(clock);
        }));
        using var admin = await LoginAsync("admin@example.com", routed.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        }));
        var (techId, technician) = await TechnicianAsync(admin);
        var (_, outsider) = await TechnicianAsync(admin);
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
            var import = new StockImport { ActorId = source.ReviewerId!.Value, CreatedAt = DateTimeOffset.UtcNow };
            import.Devices.Add(new() { ProductId = typeId, DeviceCode = code + "-main", Status = InventoryDeviceStatus.Available });
            import.Devices.Add(new() { ProductId = typeId, DeviceCode = code + "-replacement", Status = InventoryDeviceStatus.Available });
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
        var appointment = DateTimeOffset.UtcNow.AddHours(3);
        var trip = new InstallationTripRequest(await SeedOfficeAsync(), appointment, 0, 30);
        var assignmentRequest = new JobAssignmentRequest(techId, appointment, "B09", Trip: trip);
        var assignmentPath = $"/api/installation-requests/{requestId}/jobs";
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(assignmentPath, assignmentRequest)).StatusCode);
        using var signingOwner = await LoginAsync(ownerEmail, routed.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        }));
        var contract = await PublishAndSignAsync(admin, signingOwner, requestId, other);
        var originalPdf = await signingOwner.GetByteArrayAsync(contract + "/documents/1");
        Assert.Equal(HttpStatusCode.Conflict, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
        var job = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-requests/{requestId}/jobs",
            assignmentRequest));
        var jobId = job.GetProperty("id").GetInt32();
        var root = $"/api/installation-jobs/{jobId}";
        var field = root + "/field-work";
        var stock = root + "/stock-preparation";
        async Task<JsonElement> Work() => await ReadAsync(await tech.GetAsync(field));
        async Task<int> Revision() => (await Work()).GetProperty("revision").GetInt32();
        async Task<HttpStatusCode> Action(string action, EvidenceImageData[]? images = null) =>
            (await tech.PostAsJsonAsync(field + "/trip/" + action, new FieldVersion(await Revision(), images))).StatusCode;
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(field)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, await Action("depart"));
        using var accepted = await tech.PostAsJsonAsync(root + "/assignment-response", new JobResponseRequest(1, true, null));
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        var submitted = await ReadAsync(await tech.PostAsJsonAsync(stock + "/submit",
            new SaveStockPreparation(await Revision(), [new(lineId, typeId, [code + "-main"])], null)));
        var stockReport = submitted.GetProperty("report");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{stockReport.GetProperty("id").GetInt32()}/review",
            new ReviewStockPreparation(stockReport.GetProperty("version").GetInt32(), true, null))).StatusCode);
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
        var geometry = new InstallationGeometryInput(farmKey, farmShape, [new(assignedZone, zoneShape)]);
        async Task<HttpStatusCode> SaveGeometry(InstallationGeometryInput input, HttpClient? actor = null) =>
            (await (actor ?? tech).PutAsJsonAsync(field + "/reports/draft",
                new FieldReportInput(await Revision(), false, null, null, null, null, input))).StatusCode;
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "channel")], true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await SaveGeometry(geometry, other));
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
        Assert.Equal(HttpStatusCode.NoContent, await SaveGeometry(geometry));
        var saved = (await Work()).GetProperty("actualGeometry");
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
        using var configured = await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "channel")], true, null));
        Assert.Equal(HttpStatusCode.NoContent, configured.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await SaveGeometry(geometry with { Zones = [new(assignedZone, zoneShape with
            { Boundary = Box(106.01, 10.01, 106.08, 10.08) })] }));
        Assert.Equal(106m, (await Work()).GetProperty("devices")[0].GetProperty("longitude").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), false, null, "Cần sửa vị trí", appointment.AddDays(1), [image]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await SaveGeometry(geometry));
        Assert.False((await Work()).GetProperty("canComplete").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + $"/devices/{serial}/faults",
            new FieldFault(await Revision(), null, "Thiết bị không gửi dữ liệu.", [image]))).StatusCode);
        var partial = new FieldReportInput(await Revision(), false, "Lắp đặt thử", "Một thiết bị lỗi.", appointment.AddDays(1), [image]);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports", partial)).StatusCode);
        var sent = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), sent, true, null))).StatusCode);
        var fault = (await Work()).GetProperty("faults")[0];
        Assert.True(fault.GetProperty("reserved").GetBoolean());
        var from = Uri.EscapeDataString(appointment.AddDays(2).ToString("O"));
        var to = Uri.EscapeDataString(appointment.AddDays(2).AddHours(1).ToString("O"));
        async Task<bool> Free() => (await ReadAsync(await admin.GetAsync($"/api/operations/available-technicians?from={from}&to={to}&installationTrip=true")))
            .GetProperty("technicians").EnumerateArray().Any(x => x.GetProperty("id").GetInt32() == techId);
        Assert.False(await Free());
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-return"));
        Assert.Equal(HttpStatusCode.NoContent, await Action("finish-return"));
        Assert.True(await Free());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + $"/devices/{serial}/receive", new FieldVersion(await Revision()))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(field + $"/devices/{serial}/receive", new FieldVersion(await Revision()))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/trip/schedule",
            new FieldSchedule(await Revision(), trip with { AppointmentAt = appointment.AddDays(1) }))).StatusCode);
        var supplemental = await ReadAsync(await tech.PostAsJsonAsync(stock + "/submit",
            new SaveStockPreparation(await Revision(), [new(lineId, typeId, [code + "-replacement"])], null)));
        var supplementalReport = supplemental.GetProperty("report");
        Assert.True(supplemental.GetProperty("supplement").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{supplementalReport.GetProperty("id").GetInt32()}/review",
            new ReviewStockPreparation(supplementalReport.GetProperty("version").GetInt32(), true, null))).StatusCode);
        var updated = await Work();
        Assert.Equal("READY_TO_TRAVEL", updated.GetProperty("status").GetString());
        Assert.Equal(BoundaryGeometry.Serialize(actualFarm),
            BoundaryGeometry.Serialize(updated.GetProperty("actualGeometry").GetProperty("farm").GetProperty("boundary").Deserialize<BoundaryPolygon>(json)));
        Assert.Equal(2, updated.GetProperty("trips").GetArrayLength());
        Assert.Equal(code + "-replacement", updated.GetProperty("faults")[0].GetProperty("replacementSerial").GetString());
        Assert.Equal(HttpStatusCode.NoContent, await Action("depart"));
        Assert.Equal(HttpStatusCode.NoContent, await Action("arrive", [image]));
        Assert.Equal(HttpStatusCode.NoContent, await Action("start-installation"));
        var replacement = updated.GetProperty("devices")[0].GetProperty("serialId").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(field + $"/devices/{serial}",
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "channel")], true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(field + $"/devices/{replacement}",
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "channel")], true, null))).StatusCode);
        async Task RecordReading(string key, TimeSpan offset)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var nodeId = await db.SensorNodes.Where(x => x.DeviceCode == code).Select(x => x.Id).SingleAsync();
            var channelId = await db.Set<SensorChannel>().Where(x => x.SensorNodeId == nodeId).Select(x => x.Id).SingleAsync();
            var now = DateTimeOffset.UtcNow;
            var gateway = new Gateway { Code = code + "-" + key, Name = "Gateway test", GatewayType = "STATIONARY", Status = "ONLINE", CreatedAt = now };
            db.Add(new SensorReading { SensorChannelId = channelId, Gateway = gateway, SourceRecordKey = key,
                Value = 25, MeasuredAt = now.Add(offset), CollectedAt = now.Add(offset), ReceivedAt = now, IsValid = true });
            await db.SaveChangesAsync();
        }
        await RecordReading("old", TimeSpan.FromHours(-1));
        Assert.False((await Work()).GetProperty("canComplete").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Không có dữ liệu mới", null, null, [image]))).StatusCode);
        await RecordReading("fresh", TimeSpan.Zero);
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
        Assert.Equal(25m, detail.GetProperty("devices")[0].GetProperty("readings")[0].GetProperty("value").GetDecimal());
        Assert.Equal(BoundaryGeometry.Serialize(actualFarm),
            BoundaryGeometry.Serialize(detail.GetProperty("farmBoundary").Deserialize<BoundaryPolygon>(json)));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
            new FieldDecision(await Revision(), finalReport, true, null))).StatusCode);
        Assert.Equal("AWAITING_CUSTOMER_ACCEPTANCE", (await Work()).GetProperty("status").GetString());
        Assert.False(await Free());
        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await finalDb.Set<RentalContract>().AnyAsync(x => x.InstallationJobId == jobId));
        if (!customerAcceptance) return;

        using var owner = await LoginAsync(ownerEmail);
        var outsiderEmail = "b10-other-" + code + "@example.test";
        await ReadAsync(await admin.PostAsJsonAsync("/api/users", new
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
        var initialId = initialRound.GetProperty("id").GetInt32();
        var initialReportRevision = initialRound.GetProperty("reportRevision").GetInt32();
        Assert.Equal(finalReport, initialRound.GetProperty("reportId").GetInt32());
        Assert.True(initial.GetProperty("hasActualGeometry").GetBoolean());
        Assert.Equal(detail.GetProperty("farmBoundary").GetRawText(), initial.GetProperty("farmBoundary").GetRawText());
        Assert.Equal(detail.GetProperty("zones")[0].GetProperty("boundary").GetRawText(), initial.GetProperty("zones")[0].GetProperty("boundary").GetRawText());
        Assert.Equal(BoundaryGeometry.Serialize(referenceZone), await finalDb.Zones.Where(x => x.Id == assignedZone).Select(x => x.BoundaryGeoJson).SingleAsync());
        Assert.True(initial.GetProperty("canDecide").GetBoolean());
        Assert.Equal(25m, initial.GetProperty("devices")[0].GetProperty("latest")[0].GetProperty("value").GetDecimal());
        Assert.DoesNotContain("hardwareCode", initial.GetRawText());
        Assert.DoesNotContain("Đủ thiết bị", initial.GetRawText());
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
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(acceptance + "/resolution",
            new AcceptanceResolution(current.RoundId, await Revision(), "OnSite", "Đối chiếu vị trí tại trang trại"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/trip/schedule",
            new FieldSchedule(await Revision(), trip with { AppointmentAt = appointment.AddDays(2) }))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await Action("depart"));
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
        var decisions = await Task.WhenAll(owner.PostAsJsonAsync(acceptance + "/decision", current), owner.PostAsJsonAsync(acceptance + "/decision", current));
        Assert.Single(decisions, x => x.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(decisions, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("AWAITING_RENTAL_BALANCE", (await Work()).GetProperty("status").GetString());
        Assert.Equal(prepaid, await finalDb.Set<RentalContract>().AnyAsync(x => x.InstallationJobId == jobId));
        var farmId = fresh.GetProperty("requestId").GetInt32();
        Assert.Equal(prepaid, await finalDb.InstallationRequests.Where(x => x.Id == farmId).Select(x => x.Farm.IsActive).SingleAsync());
        var messagePrefix = $"Nhiệm vụ lắp đặt #{jobId}:";
        Assert.Equal(3, await finalDb.Notifications.CountAsync(x => x.Subject == "Mời nghiệm thu lắp đặt" && x.Message.StartsWith(messagePrefix)));
        if (prepaid)
        {
            Assert.Equal(HttpStatusCode.Conflict, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
            Assert.Empty((await ReadAsync(await signingOwner.GetAsync(contract + "/payments"))).EnumerateArray());
        }
        else
        {
            var checkout = await ReadAsync(await signingOwner.PostAsync(contract + "/checkout", null));
            var staleOrder = checkout.GetProperty("orderCode").GetInt64();
            await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == staleOrder)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
            Assert.Equal(HttpStatusCode.Conflict, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
            var unresolved = await ReadAsync(await signingOwner.PostAsync(contract + "/payments/" + staleOrder + "/reconcile", null));
            Assert.Equal("RECONCILIATION_REQUIRED", unresolved.GetProperty("status").GetString());
            await provider.CancelPaymentLinkAsync(staleOrder, default);
            var cancelled = await ReadAsync(await admin.PostAsync($"/api/payments/payos/{staleOrder}/reconcile", null));
            Assert.Equal("FAILED", cancelled.GetProperty("status").GetString());
            checkout = await ReadAsync(await signingOwner.PostAsync(contract + "/checkout", null));
            var repeated = await ReadAsync(await signingOwner.PostAsync(contract + "/checkout", null));
            var order = checkout.GetProperty("orderCode").GetInt64();
            Assert.NotEqual(staleOrder, order);
            Assert.Equal(order, repeated.GetProperty("orderCode").GetInt64());
            Assert.Equal(115500, checkout.GetProperty("amountVnd").GetInt64());
            var token = await finalDb.Set<PayOsTransaction>().Where(x => x.OrderCode == order).Select(x => x.PublicStatusToken).SingleAsync();
            Assert.Equal("PENDING", (await ReadAsync(await signingOwner.GetAsync("/api/payments/payos/public/" + token))).GetProperty("status").GetString());
            var issuedSetup = finalDb.Set<InstallationDeviceSetup>().Where(x => x.StockSerial.Report.JobId == jobId && x.ReleasedAt == null);
            await issuedSetup.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.FunctionalCheck, false));
            var payment = new PayOsVerifiedWebhook(true, "00", order, 115500, checkout.GetProperty("paymentLinkId").GetString()!,
                "b11-mock", DateTimeOffset.UtcNow.ToString("O"));
            for (var repeat = 0; repeat < 2; repeat++)
                Assert.Equal(HttpStatusCode.OK, (await signingOwner.PostAsJsonAsync("/api/payments/payos/webhook", payment, new JsonSerializerOptions())).StatusCode);
            Assert.Equal(1, await finalDb.Set<PayOsTransaction>().CountAsync(x => x.OrderCode == order && x.Status == "SUCCEEDED"));
            Assert.Equal("ACTIVATION_REQUIRED", (await ReadAsync(await signingOwner.GetAsync(contract))).GetProperty("status").GetString());
            Assert.Equal(BoundaryGeometry.Serialize(referenceZone), await finalDb.Zones.Where(x => x.Id == assignedZone).Select(x => x.BoundaryGeoJson).SingleAsync());
            Assert.Equal(106.05m, await finalDb.SensorNodes.Where(x => x.DeviceCode == code).Select(x => x.Longitude).SingleAsync());
            Assert.Equal(HttpStatusCode.Conflict, (await signingOwner.PostAsync(contract + "/checkout", null)).StatusCode);
            await issuedSetup.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.FunctionalCheck, true));
            for (var retry = 0; retry < 2; retry++)
                Assert.Equal(HttpStatusCode.NoContent, (await signingOwner.PostAsync(contract + "/activate", null)).StatusCode);
            var list = await admin.GetAsync("/api/payments/payos?paymentType=RENTAL_BALANCE&orderCode=" + order);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Contains("electronicRentalId", await list.Content.ReadAsStringAsync());
        }
        var active = await ReadAsync(await signingOwner.GetAsync(contract));
        Assert.Equal("ACTIVE", active.GetProperty("status").GetString());
        Assert.Equal(BoundaryGeometry.Serialize(actualFarm), await finalDb.Farms.Where(x => x.Id == farmKey).Select(x => x.BoundaryGeoJson).SingleAsync());
        Assert.Equal(BoundaryGeometry.Serialize(actualZone), await finalDb.Zones.Where(x => x.Id == assignedZone).Select(x => x.BoundaryGeoJson).SingleAsync());
        Assert.Equal(originalPdf, await signingOwner.GetByteArrayAsync(contract + "/documents/1"));
        Assert.Equal(106m, await finalDb.SensorNodes.Where(x => x.DeviceCode == code).Select(x => x.Longitude).SingleAsync());
        Assert.Equal(HttpStatusCode.OK, (await signingOwner.GetAsync($"/api/farms/{farmKey}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(zonePath, new ZoneRequest("Zone đổi", null, null, null, referenceZone))).StatusCode);
        var activation = active.GetProperty("activatedAt").GetDateTimeOffset();
        Assert.Equal(activation.AddDays(7), active.GetProperty("warrantyEndsAt").GetDateTimeOffset());
        Assert.Equal(1, await finalDb.Set<RentalContract>().CountAsync(x => x.InstallationJobId == jobId));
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
        if (expansion)
        {
            using var expansionEngineer = await LoginAsync("engineer@example.com");
            Assert.Equal(HttpStatusCode.NoContent, await Action("start-return"));
            Assert.Equal(HttpStatusCode.NoContent, await Action("finish-return"));
            await VerifyZoneExpansionAsync(finalDb, admin, signingOwner, otherOwner, expansionEngineer, tech, techId, trip,
                farmKey, zoneTerm, code, image, contract, originalPdf, clock, edge == "zone-late", edge == "zone-verification");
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
        await VerifyRentalSupplementAsync(finalDb, admin, signingOwner, otherOwner, tech, techId, trip, zoneTerm, typeId, code, image, zeroService, edge, clock);
    }

    private static async Task VerifyZoneExpansionAsync(AppDbContext db, HttpClient admin, HttpClient owner,
        HttpClient outsider, HttpClient engineer, HttpClient tech, int techId, InstallationTripRequest trip,
        int farmId, ElectronicRentalZone oldZone, string code, EvidenceImageData image, string contractPath,
        byte[] originalPdf, TestClock clock, bool late, bool verifying)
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
        await ReadAsync(await engineer.PutAsJsonAsync(lead + "/channel", new { channel = "ONLINE", expectedRevision = 0 }));
        var item = await OnlineConsultationReportTests.ImportTestProduct(admin, verifying ? 2 : 1);
        var policy = await ReadAsync(await engineer.GetAsync(lead + "/crop-flex-policy"));
        var newShape = new BoundaryPolygon("Polygon", [[[105.81, 9.81], [105.84, 9.81], [105.84, 9.84], [105.81, 9.84], [105.81, 9.81]]]);
        var wrongShape = new BoundaryPolygon("Polygon", [[[104, 9], [107, 9], [107, 11], [104, 11], [104, 9]]]);
        var zone = new OnlineReportZone(Guid.NewGuid(), request.ZoneName, "Mít", 1, null, null, null, null, "GRID",
            null, null, null, null, null, null, null, "UNVERIFIED", newShape, DeviceRecommendations: [item], RentalMonths: 0,
            CropFlex: new("STANDARD", policy.GetProperty("policyVersionId").GetInt32()));
        var content = OnlineConsultationReportTests.CompleteFixture(new OnlineReportContent("Không sử dụng tên nhập tay",
            "", 1, "ha", "Mít", null, null, null, "CUSTOMER", null, null, null, [zone]));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PutAsJsonAsync(reportPath + "/draft",
            new SaveOnlineReport(0, content with { Boundary = wrongShape }))).StatusCode);
        var saved = await ReadAsync(await engineer.PutAsJsonAsync(reportPath + "/draft", new SaveOnlineReport(0, content)));
        var submitted = await ReadAsync(await engineer.PostAsJsonAsync(reportPath + "/submit",
            new OnlineReportVersion(saved.GetProperty("version").GetInt32())));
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
        Assert.True(estimate.GetProperty("snapshot").GetProperty("cropFlex").GetProperty("enrollmentFeeVnd").GetInt64() > 0);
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

        var availability = trip with { AppointmentAt = DateTimeOffset.UtcNow.AddDays(5) };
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
        foreach (var step in new[] { "depart", "arrive", "start-installation" })
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/trip/" + step,
                new FieldVersion(await Revision(), step == "arrive" ? [image] : null))).StatusCode);
        var work = await Work();
        var survey = work.GetProperty("surveyGeometry");
        Assert.True(survey.GetProperty("farmReadOnly").GetBoolean());
        Assert.Single(survey.GetProperty("zones").EnumerateArray());
        var newZoneId = expansion.ZoneId!.Value;
        var actualShape = new BoundaryPolygon("Polygon", [[[105.812, 9.812], [105.839, 9.812], [105.839, 9.839], [105.812, 9.839], [105.812, 9.812]]]);
        var geometry = new InstallationGeometryInput(farmId, null, [new(newZoneId, new(actualShape, "MANUAL", true))]);
        async Task<HttpResponseMessage> Save(InstallationGeometryInput value) =>
            await tech.PutAsJsonAsync(field + "/reports/draft", new FieldReportInput(await Revision(), true, null, null, null, null, value));
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(geometry with { Farm = new(actualShape, "MANUAL", true) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(geometry with { Zones = [new(oldZone.ZoneId, new(actualShape, "MANUAL", true))] })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(geometry)).StatusCode);
        var serial = work.GetProperty("devices")[0].GetProperty("serialId").GetInt32();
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
            foreach (var step in new[] { "depart", "arrive", "start-installation" })
                Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/trip/" + step,
                    new FieldVersion(await Revision(), step == "arrive" ? [image] : null))).StatusCode);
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
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/sensor-channels/{channel.Id}/history")).StatusCode);
        var gateway = await db.Gateways.Where(x => x.Code == code + "-fresh").Select(x => x.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        db.Add(new SensorReading { SensorChannelId = channel.Id, GatewayId = gateway, SourceRecordKey = "fixture-" + code,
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
            ? Result(check, "DIFFERENT", "Không có điện", "Kiểm tra tại tủ điện", verifying ? "OPERATION" : "NONE") with { Images = [image] }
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
        Assert.Equal(HttpStatusCode.NoContent, await Submit());
        var reportId = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
        if (verifying)
        {
            var returnedId = reportId;
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(field + "/reports/review",
                new FieldDecision(await Revision(), reportId, true, null))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(field + "/reports/review",
                new FieldDecision(await Revision(), reportId, false, "Kiểm tra nguồn điện"))).StatusCode);
            Assert.Equal("REWORK", (await Work()).GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.NoContent, await SaveChecks(Result(power, "DIFFERENT", "Đã bố trí nguồn thay thế", "Kiểm tra lại", "NONE")));
            Assert.Equal(HttpStatusCode.NoContent, await Submit());
            reportId = (await Work()).GetProperty("reports")[0].GetProperty("id").GetInt32();
            Assert.NotEqual(returnedId, reportId);
            var previous = await ReadAsync(await admin.GetAsync(field + "/reports/" + returnedId));
            Assert.Contains(previous.GetProperty("verification").GetProperty("results").EnumerateArray(),
                x => x.GetProperty("outcome").GetString() == "DIFFERENT" && x.GetProperty("impact").GetString() == "OPERATION");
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
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync(viewPath + "/final-quote", null)).StatusCode);
        var final = (await ReadAsync(await owner.GetAsync(viewPath))).GetProperty("final");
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
            var pdf = await owner.GetByteArrayAsync(pdfPath);
            Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdf)),
                await db.Set<RentalZoneExpansionQuote>().Where(x => x.Id == paid.ZoneExpansionQuoteId).Select(x => x.AppendixSha256).SingleAsync());
            Assert.Equal(1, await db.Set<ElectronicRentalZone>().CountAsync(x => x.ElectronicRentalId == oldZone.ElectronicRentalId && x.ZoneId == newZoneId));
            Assert.Equal(BoundaryGeometry.Serialize(actualShape), await db.Zones.Where(x => x.Id == newZoneId).Select(x => x.BoundaryGeoJson).SingleAsync());
        }
        Assert.Equal(InventoryDeviceStatus.Issued, await db.Set<InventoryDevice>().Where(x => x.Id == equipment.Id).Select(x => x.Status).SingleAsync());

        await db.Set<RentalContract>().Where(c => c.Id == db.Set<ElectronicRental>()
                .Where(x => x.Id == oldZone.ElectronicRentalId).Select(x => x.RentalContractId).Single())
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.StartAt, DateTimeOffset.UtcNow.AddDays(-2))
                .SetProperty(c => c.EndAt, DateTimeOffset.UtcNow.AddHours(-1)));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(path, request)).StatusCode);
    }

    private static async Task VerifyRentalSupplementAsync(AppDbContext db, HttpClient admin, HttpClient owner, HttpClient outsider,
        HttpClient tech, int techId, InstallationTripRequest trip, ElectronicRentalZone zone,
        int typeId, string code, EvidenceImageData image, bool zeroService, string? edge, TestClock clock)
    {
        const string root = "/api/rental-supplements";
        var product = await db.PublicContent.SingleAsync(x => x.InventoryDeviceTypeId == typeId);
        product.Published = true; product.AllowRental = true; product.Available = true;
        product.EstimatedMonthlyRentVnd = 30000; product.MeasurementsJson = JsonSerializer.Serialize(new[] { code });
        var import = new StockImport { ActorId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync(),
            CreatedAt = DateTimeOffset.UtcNow };
        var device = new InventoryDevice { ProductId = typeId, DeviceCode = code + "-b12", Status = InventoryDeviceStatus.Available };
        import.Devices.Add(device);
        db.Add(import);
        await db.SaveChangesAsync();
        var originalCounts = (await db.Farms.CountAsync(), await db.Zones.CountAsync(), await db.RentalContracts.CountAsync());
        var input = new { zoneId = zone.ZoneId, revision = 0, lines = new[] { new { productId = product.Id, quantity = 1 } } };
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
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(path + "/confirm",
            new { version = 1, sha256 = quote.GetProperty("sha256").GetString(), accepted = true })).StatusCode);
        async Task Pay(string action, long expected, Action? beforeWebhook = null)
        {
            var info = await ReadAsync(await owner.PostAsync(path + action, null));
            Assert.Equal(expected, info.GetProperty("amountVnd").GetInt64());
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
        var requirement = (await ReadAsync(await tech.GetAsync(stock))).GetProperty("requirements")[0].GetProperty("lineId").GetInt32();
        var report = (await ReadAsync(await tech.PostAsJsonAsync(stock + "/submit",
            new SaveStockPreparation(await Revision(), [new(requirement, typeId, [device.DeviceCode])], null)))).GetProperty("report");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{report.GetProperty("id").GetInt32()}/review",
            new ReviewStockPreparation(report.GetProperty("version").GetInt32(), true, null))).StatusCode);
        foreach (var step in new[] { "depart", "arrive", "start-installation" })
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/trip/" + step,
                new FieldVersion(await Revision(), step == "arrive" ? [image] : null))).StatusCode);
        var work = await Work();
        Assert.False(work.GetProperty("requiresActualBoundary").GetBoolean());
        Assert.Equal(JsonValueKind.Null, work.GetProperty("verification").ValueKind);
        var officialBoundary = await db.Zones.Where(x => x.Id == zone.ZoneId).Select(x => x.BoundaryGeoJson).SingleAsync();
        Assert.NotNull(officialBoundary);
        var serialId = work.GetProperty("devices")[0].GetProperty("serialId").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(field + "/devices/" + serialId,
            new FieldSetup(await Revision(), "sensor", code, 10, 106, [new(code, "b12-channel")], true, null))).StatusCode);
        var pending = await db.SensorChannels.AsNoTracking().SingleAsync(x => x.ChannelCode == "b12-channel" && x.PendingRentalSupplementId == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/sensor-channels/{pending.Id}/history")).StatusCode);
        var gatewayId = await db.Gateways.Where(x => x.Code == code + "-fresh").Select(x => x.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        db.Add(new SensorReading { SensorChannelId = pending.Id, GatewayId = gatewayId, SourceRecordKey = "supplement-" + code,
            Value = 13, MeasuredAt = now, CollectedAt = now, ReceivedAt = now, IsValid = true });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(field + "/reports",
            new FieldReportInput(await Revision(), true, "Thiết bị bổ sung", null, null, [image]))).StatusCode);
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
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(await owner.GetByteArrayAsync(path + "/documents/1"), 0, 5));
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path + "/documents/1")).StatusCode);
        Assert.Equal(originalCounts, (await db.Farms.CountAsync(), await db.Zones.CountAsync(), await db.RentalContracts.CountAsync()));
        Assert.Single(await db.Set<RentalInstalledSerial>().Where(x => x.RentalSupplementId == id).ToArrayAsync());
        Assert.Null(await db.SensorChannels.AsNoTracking().Where(x => x.Id == pending.Id).Select(x => x.PendingRentalSupplementId).SingleAsync());
    }

    private static async Task<string> PublishAndSignAsync(HttpClient admin, HttpClient owner, int requestId, HttpClient? outsider = null)
    {
        var gate = await ReadAsync(await admin.GetAsync($"/api/electronic-rentals/assignment/{requestId}"));
        var endpoint = "/api/electronic-rentals/" + gate.GetProperty("contractId").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/electronic-rentals/terms", new
        {
            company = "Doanh nghiệp kiểm thử", address = "Cần Thơ", taxId = "TEST", representative = "Đại diện thử",
            contact = "test@example.test", terms = string.Join("\n", Enumerable.Repeat("Điều khoản tiếng Việt kiểm thử, thuê thiết bị.", 75))
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(endpoint + "/publish", null)).StatusCode);
        var row = await ReadAsync(await owner.GetAsync(endpoint));
        var doc = row.GetProperty("document");
        var hash = doc.GetProperty("sha256").GetString();
        var pdf = await owner.GetByteArrayAsync(endpoint + "/documents/1");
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
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(endpoint + "/documents/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(endpoint + "/confirm", new { version = 0, sha256 = hash, agreed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(endpoint + "/confirm", new { version = 1, sha256 = hash, agreed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(endpoint + "/confirm", new { version = 1, sha256 = hash, agreed = true })).StatusCode);
        Assert.Equal(pdf, await owner.GetByteArrayAsync(endpoint + "/documents/1"));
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

        var start = DateTimeOffset.UtcNow.AddHours(2);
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
        await using (var ownerScope = factory.Services.CreateAsyncScope())
        {
            var ownerDb = ownerScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await ownerDb.Users.SingleAsync(x => x.Email == prospectiveEmail);
            account.PasswordHash = ownerScope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(account, "Test-password-123!");
            await ownerDb.SaveChangesAsync();
        }
        using var newOwner = await LoginAsync(prospectiveEmail);
        await PublishAndSignAsync(admin, newOwner, requestId);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync(jobsPath, legacyAssignment)).StatusCode);
        var assignment = legacyAssignment with { Trip = trip };
        var job = await ReadAsync(await admin.PostAsJsonAsync(jobsPath, assignment));
        var jobId = job.GetProperty("id").GetInt32();
        Assert.Equal("PENDING_ACCEPTANCE", job.GetProperty("status").GetString());
        Assert.Equal(earliest.ToUnixTimeSeconds(), job.GetProperty("acceptanceDeadlineAt").GetDateTimeOffset().ToUnixTimeSeconds());
        var route = $"/api/installation-jobs/{jobId}";
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(route + "/assignment-response", new JobResponseRequest(1, true, null))).StatusCode);
        var details = await ReadAsync(await assigned.GetAsync(route));
        Assert.Equal("Mít", details.GetProperty("survey").GetProperty("zones")[0].GetProperty("crop").GetString());
        Assert.DoesNotContain("monthlyRentVnd", details.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cropFlex", details.GetRawText(), StringComparison.OrdinalIgnoreCase);

        async Task<bool> FreeAsync(DateTimeOffset? from = null, DateTimeOffset? to = null) =>
            (await ReadAsync(await admin.GetAsync($"/api/operations/available-technicians?from={Uri.EscapeDataString((from ?? earliest).ToString("O"))}&to={Uri.EscapeDataString((to ?? expectedReturn).ToString("O"))}&installationTrip=true")))
            .GetProperty("technicians").EnumerateArray()
            .Any(x => x.GetProperty("id").GetInt32() == techId);
        Assert.False(await FreeAsync());
        Assert.False(await FreeAsync(expectedReturn.AddMinutes(-5), expectedReturn));
        Assert.True(await FreeAsync(expectedReturn, expectedReturn.AddMinutes(10)));
        var calendar = await ReadAsync(await assigned.GetAsync($"/api/operations/calendar?from={Uri.EscapeDataString(earliest.ToString("O"))}&to={Uri.EscapeDataString(earliest.AddMinutes(5).ToString("O"))}"));
        Assert.Contains(calendar.GetProperty("installations").EnumerateArray(), x => x.GetProperty("id").GetInt32() == jobId);
        var (oldFarm, ownerBefore) = await SeedExistingFarmAsync();
        var (secondProposal, secondZone, _) = await SeedPaidAsync("owner@example.com", oldFarm, ownerBefore);
        var second = await ReadAsync(await admin.PostAsJsonAsync($"/api/installation-dossiers/{secondProposal}/confirm-paid",
            input));
        var secondId = second.GetProperty("installationRequestId").GetInt32();
        using var existingOwner = await LoginAsync("owner@example.com");
        await PublishAndSignAsync(admin, existingOwner, secondId);
        var overlapsOnlyInTravel = start.AddHours(1).AddMinutes(40);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(
            $"/api/installation-requests/{secondId}/jobs",
            assignment with { ScheduledAt = overlapsOnlyInTravel, Trip = trip with { AppointmentAt = overlapsOnlyInTravel } })).StatusCode);
        var adjacent = expectedReturn.AddMinutes(35);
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
            await jobs.ExpireAssignmentsAsync(earliest.AddSeconds(1), default);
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

    private async Task<(int ProposalId, int ZoneId, int HoldId)> SeedPaidAsync(string email, int? farmId = null, int? ownerId = null,
        ApiFactory? source = null, bool prepaid = false, int months = 3)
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
        var proposal = new DeviceProposal { ConsultationId = lead.Id, SurveyId = survey.Id, SourceReportId = report.Id,
            SourceReportRevision = 1, CreatedByUserId = engineerId, CreatedAt = now, Revision = 1,
            Status = ProposalStatus.DEPOSIT_CONFIRMED, DepositConfirmedAt = now, RequestedInstallationAt = now.AddDays(1),
            ApprovedRentalZonesJson = JsonSerializer.Serialize(new[] { new ApprovedRentalZone(key, zone.Id, zone.Name,
                months, 55000, 55000 * months, new ZoneCropFlexSnapshot("STANDARD", null, null, 1000, 3000, 1,
                    55000 * months, 16500, 49500, 55000 * months + 16500),
                [new ApprovedRentalDevice(new(1, 1, "Trong vườn", "Cảm biến", MonthlyRentVnd: 55000, Sku: "DHT11"), 55000 * months)]) },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Lines = [new ProposalLine { SurveyZoneId = zone.Id, DeviceType = "Cảm biến", InstallationLocation = "Trong vườn", Quantity = 1 }] };
        db.Add(proposal);
        await db.SaveChangesAsync();
        var type = new InventoryDeviceType { Title = "Cảm biến fixture", Sku = "B07-" + Guid.NewGuid().ToString("N")[..12] };
        db.Add(type);
        await db.SaveChangesAsync();
        var hold = new RentalStockHold { DeviceProposalId = proposal.Id, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now,
            ConfirmedAt = now, Lines = [new() { InventoryDeviceTypeId = type.Id, Sku = type.Sku, Quantity = 1 }] };
        var rent = 55000 * months;
        var deposit = prepaid ? rent : rent * 3 / 10;
        var initial = deposit + 16500;
        db.Add(new RentalDeposit { Hold = hold, PolicyVersionId = 1, RateBps = prepaid ? 10000 : 3000, RentalVnd = rent,
            DepositVnd = deposit, CropFlexFeeVnd = 16500, InitialPaymentVnd = initial, RemainingVnd = rent - deposit, CreatedAt = now });
        await db.SaveChangesAsync();
        db.Add(new PayOsTransaction { OrderCode = now.ToUnixTimeMilliseconds() * 1000 + proposal.Id, PaymentType = "RENTAL_DEPOSIT", RentalProposalId = proposal.Id,
            RentalStockHoldId = hold.Id, AmountVnd = initial, ProviderAmountVnd = initial, Status = "SUCCEEDED", PaidAt = now,
            VerifiedAt = now, CreatedAt = now, ExpiresAt = now.AddHours(48), CreatedBy = adminId });
        await db.SaveChangesAsync();
        return (proposal.Id, zone.Id, hold.Id);
    }

    private async Task<(int Id, HttpClient Client)> TechnicianAsync(HttpClient admin)
    {
        var email = $"b072-tech-{Guid.NewGuid():N}@example.test";
        var account = await ReadAsync(await admin.PostAsJsonAsync("/api/users", new
        {
            email, fullName = "Kỹ thuật viên B07", password = "Test-password-123!", roles = new[] { "Technician" }
        }));
        return (account.GetProperty("id").GetInt32(), await LoginAsync(email));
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

    private sealed class AsymmetricRouting : ISiteVisitRoutingClient
    {
        public Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct) =>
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
        Assert.True(response.IsSuccessStatusCode, content);
        using var json = JsonDocument.Parse(content);
        return json.RootElement.GetProperty("data").Clone();
    }
}

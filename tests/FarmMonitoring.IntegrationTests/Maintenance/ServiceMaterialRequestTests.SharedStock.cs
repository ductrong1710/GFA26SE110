using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed partial class ServiceMaterialRequestTests
{
    [Fact]
    public async Task Rental_and_service_quantity_reviews_compete_for_the_last_free_unit()
    {
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var technician = await LoginAsync(TechnicianEmail);
        await RentalTemplateFixture.SeedAsync(factory);
        var recommendation = await OnlineConsultationReportTests.ImportTestProduct(admin, quantity: 1);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var product = await db.PublicContent.SingleAsync(p => p.Id == recommendation.PublicContentId);
        var sku = await db.Set<InventoryDeviceType>().SingleAsync(p => p.Id == product.InventoryDeviceTypeId);
        var engineer = await db.Users.Where(u => u.Email == factory.SeedEngineerEmail).Select(u => u.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var lead = new Consultation { CustomerName = "Chủ vườn", EngineerId = engineer, CreatedAt = now, Status = ConsultationStatus.IN_PROGRESS };
        var zone = new OnlineReportZone(Guid.NewGuid(), "Khu A", null, 1, null, null, null, null, "UNKNOWN", null, [],
            null, null, null, null, null, "UNVERIFIED", null, DeviceRecommendations: [recommendation with
            { InventoryDeviceTypeId = sku.Id, Sku = sku.Sku, ProductName = product.Title, PriceRevision = product.Revision }],
            RentalMonths: 5, MonthlyRentalTotalVnd: 12000, EstimatedRentalTotalVnd: 60000);
        var content = new OnlineReportContent("Vườn", "Khu A", 1, "ha", null, null, null, null, "CUSTOMER",
            null, null, null, [zone], RentalPlanVersion: 1);
        db.Consultations.Add(lead);
        await db.SaveChangesAsync();
        var report = new OnlineConsultationReport { ConsultationId = lead.Id, EngineerId = engineer, Version = 1, Revision = 1,
            CreatedAt = now, SubmittedAt = now, Status = OnlineReportStatus.Pending,
            ContentJson = JsonSerializer.Serialize(content, JsonSerializerOptions.Web) };
        db.Add(report);
        await db.SaveChangesAsync();
        var created = await DataAsync(await technician.PostAsJsonAsync(Path, Request with { Lines = [new(sku.Id, 1)] }));
        var path = Path + "/" + created.GetProperty("id").GetInt32();
        var results = await RaceOnSkuAsync(db, sku.Id,
            () => admin.PostAsJsonAsync($"/api/consultations/{lead.Id}/online-report/review", new ReviewOnlineReport(1, true, null)),
            () => admin.PostAsJsonAsync(path + "/quantity-review", new ReviewMaterialQuantity(1, true, null)));
        var rentalWon = results[0].IsSuccessStatusCode;
        var rejected = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains(sku.Sku!, await rejected.Content.ReadAsStringAsync());
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var service = await DataAsync(await technician.GetAsync(path));
        Assert.Equal(rentalWon ? "QuantityPending" : "QuantityApproved", service.GetProperty("status").GetString());
        await db.Entry(report).ReloadAsync();
        Assert.Equal(rentalWon ? OnlineReportStatus.Approved : OnlineReportStatus.Pending, report.Status);
        Assert.Equal(rentalWon ? 1 : 0, await db.Set<RentalStockHoldLine>().Where(l => l.InventoryDeviceTypeId == sku.Id).SumAsync(l => l.Quantity));
        Assert.Equal(rentalWon ? 0 : 1, await db.Set<ServiceMaterialDecision>().CountAsync());
        await AssertBalanceAsync(admin, sku.Id, available: 0, held: 1);
        Assert.False(await db.Set<StockMovement>().AnyAsync(m => m.ServiceMaterialSerialId != null || m.InstallationStockReportId != null));
    }

    [Fact]
    public async Task Installation_picker_excludes_active_service_claims_before_issue()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var serviceTech = await LoginAsync(TechnicianEmail);
        using var installer = await LoginAsync(NextTechnicianEmail);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = await SeedAcceptedInstallationAsync(db);
        var lineId = job.InstallationRequest.Proposal.Lines.Single().Id;
        var stock = $"/api/installation-jobs/{job.Id}/stock-preparation";
        var path = $"{stock}/serials?typeId={secondProductId}&proposalLineId={lineId}";
        async Task<string?[]> Choices() => (await DataAsync(await installer.GetAsync(path)))
            .EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Contains("MF03-1", await Choices());
        var service = await ApproveQuantitiesAsync(admin, serviceTech, jobId, [new(secondProductId, 1)]);
        await DataAsync(await serviceTech.PostAsJsonAsync(service + "/serials",
            new SelectMaterialSerials(1, [new(secondProductId, "MF03-1")])));
        var options = await Choices();
        Assert.DoesNotContain("MF03-1", options);
        Assert.Contains("MF03-2", options);
        var check = await DataAsync(await installer.PostAsJsonAsync(stock + "/check-serial",
            new CheckStockSerial(secondProductId, "MF03-1", lineId)));
        Assert.False(check.GetProperty("valid").GetBoolean());
        Assert.False(await db.Set<StockMovement>().AnyAsync());
    }

    [Fact]
    public async Task Installation_and_service_technicians_compete_for_one_serial_then_issue_distinct_devices()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var serviceTech = await LoginAsync(TechnicianEmail);
        using var installer = await LoginAsync(NextTechnicianEmail);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = await SeedAcceptedInstallationAsync(db);
        var installation = $"/api/installation-jobs/{job.Id}/stock-preparation";
        var lineId = job.InstallationRequest.Proposal.Lines.Single().Id;
        var service = await ApproveQuantitiesAsync(admin, serviceTech, jobId, [new(secondProductId, 1)]);
        Task<HttpResponseMessage> SubmitInstallation(string serial) => installer.PostAsJsonAsync(installation + "/submit",
            new SaveStockPreparation(job.Revision, [new(lineId, secondProductId, [serial])], null));
        Task<HttpResponseMessage> SubmitService(string serial) => serviceTech.PostAsJsonAsync(service + "/serials",
            new SelectMaterialSerials(1, [new(secondProductId, serial)]));
        await AssertBalanceAsync(admin, secondProductId, available: 0, held: 2);
        var results = await RaceOnSkuAsync(db, secondProductId, () => SubmitInstallation("MF03-1"), () => SubmitService("MF03-1"));
        var conflict = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("MF03-1", await conflict.Content.ReadAsStringAsync());
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var installationWon = results[0].IsSuccessStatusCode;
        Assert.Equal(installationWon ? 1 : 0, await db.Set<InstallationStockReport>().CountAsync());
        Assert.Equal(installationWon ? 1 : 0, await db.Set<InstallationStockSerial>().CountAsync());
        Assert.Equal(installationWon ? 0 : 1, await db.Set<ServiceMaterialSerial>().CountAsync());
        Assert.False(await db.Set<StockMovement>().AnyAsync());

        var installationResult = installationWon ? results[0] : await SubmitInstallation("MF03-2");
        var report = (await DataAsync(installationResult)).GetProperty("report");
        if (installationWon) await DataAsync(await SubmitService("MF03-2"));
        var review = $"/api/admin/inventory/stock-requests/{report.GetProperty("id").GetInt32()}/review";
        var installationDecision = new ReviewStockPreparation(report.GetProperty("version").GetInt32(), true, null);
        var serviceDecision = new ReviewMaterialQuantity(1, true, null);
        // Discard the committed responses, then repeat the identical HTTP commands.
        using (var response = await admin.PostAsJsonAsync(review, installationDecision))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using (var response = await admin.PostAsJsonAsync(service + "/issue-review", serviceDecision))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var beforeRetry = await db.Set<StockMovement>().OrderBy(m => m.Id).Select(m => m.Id).ToArrayAsync();
        Assert.Equal(2, beforeRetry.Length);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(review, installationDecision)).StatusCode);
        var issued = await DataAsync(await admin.PostAsJsonAsync(service + "/issue-review", serviceDecision));
        Assert.Equal("Issued", issued.GetProperty("status").GetString());
        var postings = await db.Set<StockMovement>().Include(m => m.Device).OrderBy(m => m.Id).ToArrayAsync();
        Assert.Equal(beforeRetry, postings.Select(m => m.Id));
        Assert.All(postings, m => Assert.Equal(InventoryDeviceStatus.Issued, m.Device.Status));
        Assert.Equal(installationWon ? "MF03-1" : "MF03-2", Assert.Single(postings, m => m.InstallationStockReportId != null).Device.DeviceCode);
        var servicePosting = Assert.Single(postings, m => m.ServiceMaterialSerialId != null);
        Assert.Equal(installationWon ? "MF03-2" : "MF03-1", servicePosting.Device.DeviceCode);
        Assert.Equal(servicePosting.Id, issued.GetProperty("versions")[0].GetProperty("lines")[0].GetProperty("serials")[0].GetProperty("issueMovementId").GetInt32());
        await AssertBalanceAsync(admin, secondProductId, available: 0, held: 0);
    }

    private async Task<InstallationJob> SeedAcceptedInstallationAsync(AppDbContext db)
    {
        var engineer = await db.Users.Where(u => u.Email == factory.SeedEngineerEmail).Select(u => u.Id).SingleAsync();
        var incident = await db.ServiceJobs.Where(j => j.Id == jobId).Select(j => j.Incident!).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var lead = new Consultation { EngineerId = engineer, CreatedAt = now, Status = ConsultationStatus.COMPLETED };
        var survey = new FarmSurvey { Consultation = lead, Revision = 1, EngineerId = engineer, CreatedAt = now };
        var zone = new SurveyZone { Survey = survey, Name = "Khu A" };
        var proposal = new DeviceProposal { Consultation = lead, Survey = survey, CreatedByUserId = engineer,
            Revision = 1, CreatedAt = now, Status = ProposalStatus.SUBMITTED };
        proposal.Lines.Add(new ProposalLine { SurveyZone = zone, Quantity = 1, DeviceType = "Bộ kết nối" });
        var job = new InstallationJob { InstallationRequest = new InstallationRequest { Proposal = proposal,
            OwnerId = incident.ReporterId, FarmId = incident.FarmId, SubmittedByUserId = engineer, SubmittedAt = now,
            Status = InstallationRequestStatus.APPROVED, SurveyZoneLinksJson = "[]" }, TechnicianId = nextTechnicianId,
            ScheduledAt = now, ScheduledEndAt = now.AddHours(1), CreatedAt = now, Status = InstallationJobStatus.ACCEPTED };
        db.Add(job);
        db.Add(new RentalStockHold { Proposal = proposal, CreatedAt = now, ConfirmedAt = now, Status = RentalStockHoldStatus.Confirmed,
            Lines = [new RentalStockHoldLine { InventoryDeviceTypeId = secondProductId, Quantity = 1 }] });
        await db.SaveChangesAsync();
        var device = new OnlineReportDeviceRecommendation(null, 1, null, InventoryDeviceTypeId: secondProductId);
        proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(new[] { new ApprovedRentalZone(Guid.NewGuid(), zone.Id,
            zone.Name, 1, 0, 0, null, [new(device, 0)]) }, JsonSerializerOptions.Web);
        await db.SaveChangesAsync();
        return job;
    }

    private static async Task<HttpResponseMessage[]> RaceOnSkuAsync(AppDbContext db, int sku,
        Func<Task<HttpResponseMessage>> first, Func<Task<HttpResponseMessage>> second)
    {
        // Hold the shared SKU until both independent HTTP transactions are waiting in PostgreSQL.
        await using var gate = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM inventory_device_types WHERE "Id" = {sku} FOR UPDATE""");
        var responses = Task.WhenAll(first(), second());
        var bothWaiting = false;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (timer.Elapsed < TimeSpan.FromSeconds(10) && !responses.IsCompleted)
            {
                var waiting = await db.Database.SqlQueryRaw<int>("""
                    SELECT count(*)::int AS "Value" FROM pg_stat_activity
                    WHERE datname = current_database() AND pid <> pg_backend_pid() AND wait_event_type = 'Lock'
                    AND query ILIKE '%inventory_device_types%' AND query ILIKE '%FOR UPDATE%'
                    """).SingleAsync();
                if (waiting == 2) { bothWaiting = true; break; }
                await db.Database.ExecuteSqlRawAsync("SELECT pg_stat_clear_snapshot()");
                await Task.Delay(20);
            }
        }
        finally { await gate.RollbackAsync(); }
        var result = await responses;
        Assert.True(bothWaiting, "Both transactions must contend for the shared SKU lock.");
        return result;
    }

    private static async Task AssertBalanceAsync(HttpClient admin, int sku, int available, int held)
    {
        var stock = await DataAsync(await admin.GetAsync("/api/admin/inventory/products"));
        var product = stock.EnumerateArray().Single(p => p.GetProperty("id").GetInt32() == sku);
        Assert.Equal(available, product.GetProperty("availableQuantity").GetInt32());
        Assert.Equal(held, product.GetProperty("heldQuantity").GetInt32());
    }
}

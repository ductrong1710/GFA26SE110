using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class CropConversionMigrationTests
{
    [Fact]
    public async Task Report5_TC_161_unrelated_owner_cannot_read_or_confirm_crop_conversion()
    {
        var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider { ReflectVerifiedWebhook = true };
        await using var factory = new ApiFactory { PaymentProvider = provider };
        await factory.InitializeAsync();
        await using var seed = factory.Services.CreateAsyncScope();
        var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
        var engineer = await db.Users.SingleAsync(x => x.Email == "engineer@example.com");
        var admin = await db.Users.SingleAsync(x => x.Email == "admin@example.com");
        var now = DateTimeOffset.UtcNow;
        var farm = new Farm { Name = "Fixture", IsActive = true, CreatedAt = now };
        db.Add(new UserFarm { Farm = farm, User = owner, CreatedAt = now });
        var first = new Zone { Farm = farm, Name = "Zone 1", CreatedAt = now };
        var second = new Zone { Farm = farm, Name = "Zone 2", CreatedAt = now };
        var consultation = new Consultation { Farm = farm, Owner = owner, CustomerName = owner.FullName,
            Phone = "0900000000", CreatedAt = now, Status = ConsultationStatus.COMPLETED };
        var survey = new FarmSurvey { Consultation = consultation, Engineer = engineer, Revision = 1, CreatedAt = now,
            Zones = [new() { Name = first.Name, Crop = "Cà chua" }, new() { Name = second.Name, Crop = "Cà chua" }] };
        var proposal = new DeviceProposal { Consultation = consultation, Survey = survey, CreatedByUser = engineer,
            Status = ProposalStatus.DEPOSIT_CONFIRMED, Revision = 1, CreatedAt = now };
        var request = new InstallationRequest { Proposal = proposal, Farm = farm, Owner = owner, SubmittedByUser = engineer,
            SubmittedAt = now, Status = InstallationRequestStatus.APPROVED };
        var job = new InstallationJob { InstallationRequest = request, TechnicianId = engineer.Id, ScheduledAt = now.AddDays(-8),
            ScheduledEndAt = now.AddDays(-8).AddHours(2), Status = InstallationJobStatus.APPROVED, CreatedAt = now.AddDays(-9) };
        db.AddRange(first, second, job);
        db.Add(new RentalStockHold { Proposal = proposal, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now });
        await db.SaveChangesAsync();
        var hold = await db.Set<RentalStockHold>().SingleAsync();
        var payment = new PayOsTransaction { PaymentType = "RENTAL_DEPOSIT", OrderCode = 1400001,
            RentalProposal = proposal, RentalStockHoldId = hold.Id, CreatedBy = owner.Id, AmountVnd = 60000,
            CreatedAt = now, ExpiresAt = now.AddDays(2), Status = "SUCCEEDED" };
        db.Add(payment);
        await db.SaveChangesAsync();
        var start = now.AddDays(-10);
        var end = now.AddMonths(2);
        var rental = new ElectronicRental { Proposal = proposal, Request = request, DepositTransactionId = payment.Id,
            RentalContract = new RentalContract { InstallationJob = job, FarmId = farm.Id, OwnerId = owner.Id,
                StartAt = start, EndAt = end, Status = RentalStatus.ACTIVE, CreatedAt = start },
            CreatedAt = start, ActivatedAt = start, SnapshotJson = "{}",
            Zones = [new() { ZoneId = first.Id, SurveyZoneId = survey.Zones[0].Id, StartsAt = start, EndsAt = end, Months = 2 },
                new() { ZoneId = second.Id, SurveyZoneId = survey.Zones[1].Id, StartsAt = start, EndsAt = end, Months = 2 }] };
        db.Add(rental);
        await db.SaveChangesAsync();


        using var adminClient = factory.CreateApiClient();
        var adminLogin = await adminClient.PostAsJsonAsync("/api/auth/login", new { email = admin.Email, password = "Test-password-123!" });
        adminLogin.EnsureSuccessStatusCode();
        adminClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await adminLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var email = $"r5-unrelated-{Guid.NewGuid():N}@example.test";
        (await factory.CreateFixtureUserAsync(adminClient, new { email, fullName = "Unrelated owner", password = "Test-password-123!", roles = new[] { "FarmOwner" } })).EnsureSuccessStatusCode();
        using var outsider = factory.CreateApiClient();
        var login = await outsider.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        outsider.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var drafts = seed.ServiceProvider.GetRequiredService<ICropConversionRepository>();
        var id = await drafts.CreateAsync(owner.Id, first.Id, new("Rau", null, null), default);
        var path = $"/api/crop-conversions/{id}";
        var before = await drafts.GetAsync(owner.Id, id, default);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path)).StatusCode);
        Assert.Contains((await outsider.PostAsJsonAsync(path + "/estimate/confirm",
            new CropConversionEstimateConsent(1, "fixture", true))).StatusCode,
            new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        var after = await drafts.GetAsync(owner.Id, id, default);
        Assert.Equal(before.Request, after.Request);
        Assert.Null(after.Estimate);
    }

    [Fact]
    public async Task Serializes_intake_on_a_zone_and_keeps_legacy_rental_and_payment_separate()
    {
        var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider { ReflectVerifiedWebhook = true };
        await using var factory = new ApiFactory { PaymentProvider = provider };
        await factory.InitializeAsync();
        await using var seed = factory.Services.CreateAsyncScope();
        var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
        var engineer = await db.Users.SingleAsync(x => x.Email == "engineer@example.com");
        var admin = await db.Users.SingleAsync(x => x.Email == "admin@example.com");
        var now = DateTimeOffset.UtcNow;
        var farm = new Farm { Name = "Fixture", IsActive = true, CreatedAt = now };
        db.Add(new UserFarm { Farm = farm, User = owner, CreatedAt = now });
        var first = new Zone { Farm = farm, Name = "Zone 1", CreatedAt = now };
        var second = new Zone { Farm = farm, Name = "Zone 2", CreatedAt = now };
        var consultation = new Consultation { Farm = farm, Owner = owner, CustomerName = owner.FullName,
            Phone = "0900000000", CreatedAt = now, Status = ConsultationStatus.COMPLETED };
        var survey = new FarmSurvey { Consultation = consultation, Engineer = engineer, Revision = 1, CreatedAt = now,
            Zones = [new() { Name = first.Name, Crop = "Cà chua" }, new() { Name = second.Name, Crop = "Cà chua" }] };
        var proposal = new DeviceProposal { Consultation = consultation, Survey = survey, CreatedByUser = engineer,
            Status = ProposalStatus.DEPOSIT_CONFIRMED, Revision = 1, CreatedAt = now };
        var request = new InstallationRequest { Proposal = proposal, Farm = farm, Owner = owner, SubmittedByUser = engineer,
            SubmittedAt = now, Status = InstallationRequestStatus.APPROVED };
        var job = new InstallationJob { InstallationRequest = request, TechnicianId = engineer.Id, ScheduledAt = now.AddDays(-8),
            ScheduledEndAt = now.AddDays(-8).AddHours(2), Status = InstallationJobStatus.APPROVED, CreatedAt = now.AddDays(-9) };
        db.AddRange(first, second, job);
        db.Add(new RentalStockHold { Proposal = proposal, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now });
        await db.SaveChangesAsync();
        var hold = await db.Set<RentalStockHold>().SingleAsync();
        var payment = new PayOsTransaction { PaymentType = "RENTAL_DEPOSIT", OrderCode = 1400001,
            RentalProposal = proposal, RentalStockHoldId = hold.Id, CreatedBy = owner.Id, AmountVnd = 60000,
            CreatedAt = now, ExpiresAt = now.AddDays(2), Status = "SUCCEEDED" };
        db.Add(payment);
        await db.SaveChangesAsync();
        var start = now.AddDays(-10);
        var end = now.AddMonths(2);
        var rental = new ElectronicRental { Proposal = proposal, Request = request, DepositTransactionId = payment.Id,
            RentalContract = new RentalContract { InstallationJob = job, FarmId = farm.Id, OwnerId = owner.Id,
                StartAt = start, EndAt = end, Status = RentalStatus.ACTIVE, CreatedAt = start },
            CreatedAt = start, ActivatedAt = start, SnapshotJson = "{}",
            Zones = [new() { ZoneId = first.Id, SurveyZoneId = survey.Zones[0].Id, StartsAt = start, EndsAt = end, Months = 2 },
                new() { ZoneId = second.Id, SurveyZoneId = survey.Zones[1].Id, StartsAt = start, EndsAt = end, Months = 2 }] };
        db.Add(rental);
        await db.SaveChangesAsync();

        var drafts = seed.ServiceProvider.GetRequiredService<ICropConversionRepository>();
        Assert.Equal(0, (await drafts.EligibilityAsync(owner.Id, first.Id, default))!.CropFlex.AvailableVnd);
        await Assert.ThrowsAsync<AccessDeniedException>(() => drafts.EligibilityAsync(engineer.Id, first.Id, default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => drafts.CreateAsync(owner.Id, first.Id, new("cà chua", null, null), default));
        var attempts = await Task.WhenAll(TryCreateAsync(first.Id), TryCreateAsync(first.Id));
        var id = Assert.Single(attempts.OfType<int>());
        Assert.Equal(id, (await drafts.EligibilityAsync(owner.Id, first.Id, default))!.OpenRequestId);
        var detail = await drafts.GetAsync(owner.Id, id, default);
        Assert.Equal(first.Id, detail.Request.ZoneId);
        Assert.Equal("Cà chua", detail.Request.PreviousCrop);
        Assert.Empty(detail.Devices);
        await Assert.ThrowsAsync<NotFoundException>(() => drafts.GetAsync(engineer.Id, id, default));

        var supplements = seed.ServiceProvider.GetRequiredService<RentalSupplementRepository>();
        await Assert.ThrowsAsync<ConflictException>(() => supplements.SubmitAsync(owner.Id, null,
            new(first.Id, 0, []), default));
        db.Add(new RentalSupplement { RentalZoneId = rental.Zones[1].Id, OwnerId = owner.Id, CreatedAt = now });
        await db.SaveChangesAsync();
        Assert.Null(await TryCreateAsync(second.Id));
        Assert.True((await drafts.EligibilityAsync(owner.Id, second.Id, default))!.HasConflictingRequest);
        var supplement = await db.Set<RentalSupplement>().SingleAsync();
        supplement.Status = RentalSupplementStatus.Cancelled;
        await db.SaveChangesAsync();
        var fieldId = Assert.IsType<int>(await TryCreateAsync(second.Id));

        var lead = await db.Consultations.SingleAsync(x => x.Id == detail.Request.ConsultationId);
        lead.EngineerId = engineer.Id;
        lead.Status = ConsultationStatus.IN_PROGRESS;
        lead.Channel = "ONLINE";
        await db.SaveChangesAsync();
        using var engineerClient = await LoginAsync("engineer@example.com");
        using var adminClient = await LoginAsync("admin@example.com");
        var reportPath = "/api/consultations/" + lead.Id + "/online-report";
        var content = new
        {
            farmName = "Name from client", address = "Address", areaUnit = "ha", crop = "Dưa leo",
            description = "Tình trạng trang trại", monitoringNeeds = "Nhiệt độ", verification = "CUSTOMER",
            zones = new[] { new { key = Guid.NewGuid(), name = "Name from client", crop = "Modified", growth = "Cây con",
                description = "Khảo sát", cropCondition = "Dự kiến", power = "UNKNOWN", monitoring = Array.Empty<string>(),
                notes = "Không có", verification = "CUSTOMER" } }
        };
        var draft = await JsonAsync(await engineerClient.PutAsJsonAsync(reportPath + "/draft", new
        {
            expectedVersion = 0, expectedProcessingVersion = 0, content
        }));
        Assert.Equal(first.Name, draft.GetProperty("content").GetProperty("zones")[0].GetProperty("name").GetString());
        Assert.Equal("Dưa leo", draft.GetProperty("content").GetProperty("zones")[0].GetProperty("crop").GetString());
        var submitted = await JsonAsync(await engineerClient.PostAsJsonAsync(reportPath + "/submit", new
        {
            expectedVersion = draft.GetProperty("version").GetInt32(), expectedProcessingVersion = 0
        }));
        var approved = await JsonAsync(await adminClient.PostAsJsonAsync(reportPath + "/review", new
        {
            expectedVersion = submitted.GetProperty("version").GetInt32(), approve = true
        }));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        Assert.Equal("Planning", (await drafts.GetAsync(owner.Id, id, default)).Request.Status);
        var estimate = await drafts.PreviewAsync(engineer.Id, id, new(SupplementRent.VietnamDate(now), null, false, []), default);
        Assert.Equal(0, estimate.Cost.CustomerPayable);
        Assert.Equal(1, await db.DeviceProposals.CountAsync());
        Assert.Equal(1, await db.Set<PayOsTransaction>().CountAsync());
        Assert.Equal(1, await db.Set<RentalStockHold>().CountAsync());
        Assert.Equal(2, await db.Set<CropConversion>().CountAsync());
        Assert.Equal(2, await db.Zones.CountAsync());

        rental.Zones[0].EndsAt = now.AddHours(23);
        await db.SaveChangesAsync();
        var noWork = new CropConversionPreviewInput(SupplementRent.VietnamDate(now), null, false, [], "Giữ thiết bị");
        var path = $"/api/crop-conversions/{id}";
        using var ownerClient = await LoginAsync(owner.Email);
        var plan = await JsonAsync(await engineerClient.PutAsJsonAsync(path + "/plan", new CropConversionPlanSave(0, noWork)));
        Assert.Equal(1, plan.GetProperty("version").GetInt32());
        Assert.Equal("Giữ thiết bị", (await drafts.GetAsync(engineer.Id, id, default)).Plan!.Snapshot.Input.Notes);
        Assert.Null((await drafts.GetAsync(owner.Id, id, default)).Plan);
        Assert.Null((await drafts.GetAsync(admin.Id, id, default)).Plan);
        Assert.Equal(HttpStatusCode.Conflict, (await engineerClient.PutAsJsonAsync(path + "/plan", new CropConversionPlanSave(0, noWork))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await engineerClient.PostAsync(path + "/plan/1/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsJsonAsync(path + "/plan/review",
            new CropConversionPlanDecision(1, false, "Làm rõ nhu cầu"))).StatusCode);
        Assert.Equal("Returned", (await drafts.GetAsync(engineer.Id, id, default)).Plan!.Status);
        await JsonAsync(await engineerClient.PutAsJsonAsync(path + "/plan", new CropConversionPlanSave(1, noWork)));
        Assert.Equal(HttpStatusCode.NoContent, (await engineerClient.PostAsync(path + "/plan/2/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PostAsJsonAsync(path + "/plan/review", new CropConversionPlanDecision(1, true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsJsonAsync(path + "/plan/review", new CropConversionPlanDecision(2, true, null))).StatusCode);
        var noWorkEstimate = (await drafts.GetAsync(owner.Id, id, default)).Estimate!;
        Assert.Equal(rental.Zones[0].EndsAt.ToUnixTimeMilliseconds(), noWorkEstimate.Snapshot.ExpiresAt.ToUnixTimeMilliseconds());
        var consent = new CropConversionEstimateConsent(noWorkEstimate.Version, noWorkEstimate.Sha256, true);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineerClient.PostAsJsonAsync(path + "/estimate/confirm", consent)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(path + "/estimate/confirm", consent with { Sha256 = "wrong" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.PostAsJsonAsync(path + "/estimate/confirm", consent)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.PostAsJsonAsync(path + "/estimate/confirm", consent)).StatusCode);
        var noWorkReady = await drafts.GetAsync(owner.Id, id, default);
        Assert.Equal("ReadyWithoutFieldWork", noWorkReady.Request.Status);
        Assert.Null(noWorkReady.Estimate!.InstallationRequestId);
        var beforeResult = await drafts.EligibilityAsync(owner.Id, first.Id, default);
        Assert.Equal(noWorkReady.Request.PreviousCrop, beforeResult!.Crop);
        var resultInput = new CropConversionResultInput(noWorkEstimate.Version, noWorkEstimate.Sha256, "Giữ nguyên thiết bị và kết nối");
        Assert.Equal(HttpStatusCode.Forbidden, (await engineerClient.PostAsJsonAsync(path + "/result", resultInput)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsJsonAsync(path + "/result", resultInput)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsJsonAsync(path + "/result", resultInput)).StatusCode);
        var resultReady = await drafts.GetAsync(owner.Id, id, default);
        Assert.Equal("AwaitingOwnerResult", resultReady.Request.Status);
        Assert.True(resultReady.CanConfirmResult);
        Assert.Equal(beforeResult.Crop, (await drafts.EligibilityAsync(owner.Id, first.Id, default))!.Crop);
        var result = Assert.IsType<CropConversionResultView>(resultReady.Result);
        Assert.Equal(0, result.Snapshot.CustomerPayableVnd);
        Assert.Equal(0, result.Snapshot.SupportUsedVnd);
        var confirmResult = new CropConversionEstimateConsent(result.Version, result.Sha256, true);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(path + "/result/confirm",
            confirmResult with { Sha256 = noWorkEstimate.Sha256 })).StatusCode);
        var decisions = await Task.WhenAll(
            ownerClient.PostAsJsonAsync(path + "/result/confirm", confirmResult),
            ownerClient.PostAsJsonAsync(path + "/result/confirm", confirmResult));
        Assert.All(decisions, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        var completed = await drafts.GetAsync(owner.Id, id, default);
        Assert.Equal("Completed", completed.Request.Status);
        Assert.NotNull(completed.Result!.CompletedAt);
        var current = await drafts.EligibilityAsync(owner.Id, first.Id, default);
        Assert.Equal(completed.Request.RequestedCrop, current!.Crop);
        Assert.Null(current.OpenRequestId);
        Assert.False(await db.InstallationRequests.AnyAsync(x => x.CropConversionEstimate!.ConversionId == id));
        Assert.Equal(1, await db.Set<PayOsTransaction>().CountAsync());
        Assert.Equal(1, await db.Set<RentalStockHold>().CountAsync());
        Assert.Empty(await db.Set<CropFlexAllocation>().ToArrayAsync());

        await VerifyFieldWorkAsync(fieldId);
        await VerifyNoWorkWithApprovedAmountAsync();
        await VerifyExpiredTripCanReturnAsync();
        await VerifyCrossFlowRequestRaceAsync();

        async Task VerifyCrossFlowRequestRaceAsync()
        {
            var raceZone = new Zone { FarmId = farm.Id, Name = "Cross-flow race", CreatedAt = now };
            db.Add(raceZone);
            await db.SaveChangesAsync();
            db.Add(new ElectronicRentalZone { ElectronicRentalId = rental.Id, ZoneId = raceZone.Id, SurveyZoneId = survey.Zones[0].Id,
                StartsAt = start, EndsAt = end, Months = 2 });
            var product = await db.PublicContent.SingleAsync(p => p.Available && p.AllowRental && p.Published);
            var raceStock = new StockImport { ActorId = admin.Id, CreatedAt = now };
            raceStock.Devices.Add(new InventoryDevice { ProductId = product.InventoryDeviceTypeId!.Value,
                DeviceCode = "B911-RACE", Status = InventoryDeviceStatus.Available });
            db.Add(raceStock);
            await db.SaveChangesAsync();
            var stockCount = await db.Set<RentalStockHold>().CountAsync();
            var payCount = await db.Set<PayOsTransaction>().CountAsync();
            var both = await Task.WhenAll(
                ownerClient.PostAsJsonAsync($"/api/crop-conversions/zones/{raceZone.Id}", new CropConversionInput("Đậu bắp", null, null)),
                ownerClient.PostAsJsonAsync("/api/rental-supplements", new RentalSupplementRepository.RequestInput(
                    raceZone.Id, 0, [new(product.Id, 1)])));
            Assert.Single(both, response => response.IsSuccessStatusCode);
            Assert.Single(both, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(1, await db.Set<CropConversion>().CountAsync(x => x.ZoneId == raceZone.Id) +
                await db.Set<RentalSupplement>().CountAsync(x => x.RentalZone.ZoneId == raceZone.Id));
            Assert.Equal(stockCount, await db.Set<RentalStockHold>().CountAsync());
            Assert.Equal(payCount, await db.Set<PayOsTransaction>().CountAsync());
        }

        async Task VerifyExpiredTripCanReturnAsync()
        {
            var technician = new User
            {
                Email = "crop-trip-return@example.test", FullName = "KTV hoàn kho", IsActive = true,
                PasswordHash = "fixture", CreatedAt = now
            };
            technician.UserRoles.Add(new UserRole { RoleId = await db.Set<Role>().Where(x => x.Name == "Technician").Select(x => x.Id).SingleAsync() });
            db.Add(technician);
            await db.SaveChangesAsync();
            var conversionId = await drafts.CreateAsync(owner.Id, first.Id, new("Chuyển cây dừng công tác", null, null), default);
            var conversion = await db.Set<CropConversion>().SingleAsync(x => x.Id == conversionId);
            var prior = await db.Set<CropConversionEstimate>().AsNoTracking().Include(x => x.Plan)
                .Where(x => x.ConversionId == fieldId).OrderByDescending(x => x.Version).FirstAsync();
            var priorSnapshot = CropConversionRepository.ReadEstimate(prior);
            var basis = priorSnapshot.Plan with
            {
                PreviousCrop = conversion.PreviousCrop, RequestedCrop = conversion.RequestedCrop,
                ZoneEndsAt = rental.Zones[0].EndsAt, Items = [], CountBefore = 0, CountAfter = 0,
                Input = priorSnapshot.Plan.Input with { ConfigureZone = true, Lines = [] }
            };
            var snapshotJson = JsonSerializer.Serialize(priorSnapshot with { Plan = basis, PlanVersion = 1, Version = 1 },
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var planned = new CropConversionPlan
            {
                ConversionId = conversionId, AuthorId = engineer.Id, SurveyReportId = prior.Plan.SurveyReportId, Version = 1,
                Status = CropConversionPlanStatus.Approved, SnapshotJson = prior.Plan.SnapshotJson, CreatedAt = now.AddDays(-1)
            };
            var estimate = new CropConversionEstimate
            {
                Plan = planned, ConversionId = conversionId, Version = 1, Status = CropConversionEstimateStatus.Accepted,
                AcceptedAt = now.AddDays(-1), AcceptedById = owner.Id, CreatedAt = now.AddDays(-1), ExpiresAt = now.AddHours(-2),
                SnapshotJson = snapshotJson, Sha256 = ZoneExpansionRepository.Hash(snapshotJson),
                Hold = new RentalStockHold { CropConversionId = conversionId, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now.AddDays(-1) }
            };
            conversion.Status = CropConversionStatus.Exception;
            conversion.ExecutionDeadlineAt = now.AddMinutes(-1);
            var request = new InstallationRequest { CropConversionEstimate = estimate, Farm = farm, Owner = owner,
                SubmittedByUser = owner, SubmittedAt = now.AddDays(-1), Status = InstallationRequestStatus.APPROVED };
            var tripPlan = new InstallationTripPlan("OFFICE_1", "Trụ sở", 15, 60, 600, 600, now.AddHours(-3), now.AddHours(-2),
                now.AddHours(-1), now.AddMinutes(-1), now.AddMinutes(10));
            var tripJson = JsonSerializer.Serialize(tripPlan, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var installation = new InstallationJob
            {
                InstallationRequest = request, TechnicianId = technician.Id, CreatedAt = now.AddDays(-1),
                ScheduledAt = tripPlan.AppointmentAt, ScheduledEndAt = tripPlan.ExpectedCompletionAt, TripPlanJson = tripJson,
                Status = InstallationJobStatus.IN_PROGRESS
            };
            db.Add(installation);
            var trip = new InstallationTrip { Job = installation, TechnicianId = technician.Id, PlanJson = tripJson, Number = 1,
                DepartedAt = now.AddHours(-2), ArrivedAt = now.AddHours(-1), InstallationStartedAt = now.AddHours(-1) };
            db.Add(trip);
            await db.SaveChangesAsync();
            await using var workScope = factory.Services.CreateAsyncScope();
            var work = workScope.ServiceProvider.GetRequiredService<IInstallationFieldRepository>();
            Assert.True((await work.GetAsync(installation.Id, technician.Id, now, default)).CanReturnFromException);
            await work.TransitionAsync(installation.Id, technician.Id, "start-return", new(installation.Revision), now, default);
            var returning = await work.GetAsync(installation.Id, technician.Id, now, default);
            await work.TransitionAsync(installation.Id, technician.Id, "finish-return", new(returning.Revision), now.AddMinutes(1), default);
            var done = await work.GetAsync(installation.Id, technician.Id, now.AddMinutes(1), default);
            Assert.NotNull(done.Trips.Single().ReturnedAt);
            Assert.Null(done.Trips.Single().InstallationCompletedAt);
            Assert.Equal("WAITING_SUPPLEMENT", done.Status);
            Assert.Equal(CropConversionStatus.Exception, await db.Set<CropConversion>().Where(x => x.Id == conversionId).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.CropConversionId == conversionId).Select(x => x.Status).SingleAsync());
        }

        async Task VerifyNoWorkWithApprovedAmountAsync()
        {
            const long approvedAmount = 50000;
            var paidId = await drafts.CreateAsync(owner.Id, first.Id, new("Chuyển cây có phí đã duyệt", null, null), default);
            var row = await db.Set<CropConversion>().SingleAsync(x => x.Id == paidId);
            var basis = await db.Set<CropConversionPlan>().AsNoTracking().SingleAsync(x =>
                x.ConversionId == id && x.Version == noWorkEstimate.Snapshot.PlanVersion);
            var plan = new CropConversionPlan
            {
                ConversionId = paidId, Version = 1, AuthorId = basis.AuthorId, SurveyReportId = basis.SurveyReportId,
                Status = CropConversionPlanStatus.Approved, CreatedAt = now, SnapshotJson = basis.SnapshotJson
            };
            var original = noWorkEstimate.Snapshot.Plan;
            // Model an approved pricing snapshot. Current catalog pricing for unchanged equipment naturally returns zero.
            var priced = original.Price with { NewRentalVnd = approvedAmount, Cost = original.Price.Cost with
            {
                RentalDifference = approvedAmount, CustomerPayable = approvedAmount, EligibleCost = approvedAmount
            } };
            var snapshot = noWorkEstimate.Snapshot with
            {
                PlanVersion = 1, Version = 1, Plan = original with { Price = priced, RequestedCrop = row.RequestedCrop }
            };
            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var acceptedEstimate = new CropConversionEstimate
            {
                ConversionId = paidId, Plan = plan, Version = 1, Status = CropConversionEstimateStatus.Accepted,
                AcceptedAt = now, AcceptedById = owner.Id, CreatedAt = now, ExpiresAt = rental.Zones[0].EndsAt,
                SnapshotJson = json, Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)))
            };
            db.Add(acceptedEstimate);
            row.Status = CropConversionStatus.ReadyWithoutFieldWork;
            row.ExecutionDeadlineAt = now.AddHours(2);
            await db.SaveChangesAsync();
            var paidPath = "/api/crop-conversions/" + paidId;
            var publish = new CropConversionResultInput(1, acceptedEstimate.Sha256, "Chênh lệch tiền thuê đã duyệt.");
            Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsJsonAsync(paidPath + "/result", publish)).StatusCode);
            using var premature = await ownerClient.PostAsync(paidPath + "/payments/checkout", null);
            Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);
            var published = (await drafts.GetAsync(owner.Id, paidId, default)).Result!;
            Assert.Equal(approvedAmount, published.Snapshot.CustomerPayableVnd);
            var republish = publish with { Note = "Chênh lệch thuê theo báo giá và biên bản đã duyệt.", ExpectedResultVersion = published.Version };
            Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsJsonAsync(paidPath + "/result", republish)).StatusCode);
            var revised = (await drafts.GetAsync(owner.Id, paidId, default)).Result!;
            Assert.NotEqual(published.Sha256, revised.Sha256);
            Assert.Equal(published.Version + 1, revised.Version);
            Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(paidPath + "/result/confirm",
                new CropConversionEstimateConsent(published.Version, published.Sha256, true))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.PostAsJsonAsync(paidPath + "/result/confirm",
                new CropConversionEstimateConsent(revised.Version, revised.Sha256, true))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.PostAsync(paidPath + "/payments/checkout", null)).StatusCode);
            var paymentPath = paidPath + "/payments";
            var payment = await JsonAsync(await ownerClient.PostAsync(paymentPath + "/checkout", null));
            var repeat = await JsonAsync(await ownerClient.PostAsync(paymentPath + "/checkout", null));
            Assert.Equal(1, provider.Creates);
            Assert.Equal(payment.GetProperty("orderCode").GetString(), repeat.GetProperty("orderCode").GetString());
            Assert.Equal("AwaitingPayment", (await drafts.GetAsync(owner.Id, paidId, default)).Request.Status);
            Assert.Equal(completed.Request.RequestedCrop, (await drafts.EligibilityAsync(owner.Id, first.Id, default))!.Crop);
            using var webhook = factory.CreateApiClient();
            var callback = new PayOsVerifiedWebhook(true, "00", long.Parse(payment.GetProperty("orderCode").GetString()!),
                approvedAmount, payment.GetProperty("paymentLinkId").GetString()!, "crop-fixture", DateTimeOffset.UtcNow.ToString("O"));
            var providerPath = "/api/payments/payos/webhook";
            Assert.Equal(HttpStatusCode.OK, (await webhook.PostAsJsonAsync(providerPath, callback with { Amount = approvedAmount + 1 },
                new JsonSerializerOptions())).StatusCode);
            Assert.Equal("AwaitingPayment", (await drafts.GetAsync(owner.Id, paidId, default)).Request.Status);
            Assert.Equal(HttpStatusCode.OK, (await webhook.PostAsJsonAsync(providerPath, callback, new JsonSerializerOptions())).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await webhook.PostAsJsonAsync(providerPath, callback, new JsonSerializerOptions())).StatusCode);
            var after = await drafts.GetAsync(owner.Id, paidId, default);
            Assert.Equal("Completed", after.Request.Status);
            Assert.Equal(2, after.SettlementHistory!.Length);
            var transaction = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.CropConversionId == paidId);
            Assert.Equal("SUCCEEDED", transaction.Status);
            Assert.Equal("CROP_CONVERSION", transaction.PaymentType);
            Assert.Null(transaction.ElectronicRentalId);
            Assert.Null(transaction.RentalProposalId);
            Assert.False(await db.InstallationRequests.AnyAsync(x => x.CropConversionEstimate!.ConversionId == paidId));
        }

        async Task VerifyFieldWorkAsync(int conversionId)
        {
            var conversion = await db.Set<CropConversion>().Include(x => x.Consultation).SingleAsync(x => x.Id == conversionId);
            var originalReport = await db.Set<OnlineConsultationReport>().AsNoTracking().SingleAsync(x => x.ConsultationId == lead.Id);
            conversion.Status = CropConversionStatus.Planning;
            conversion.Consultation.EngineerId = engineer.Id;
            db.Add(new OnlineConsultationReport { ConsultationId = conversion.ConsultationId, EngineerId = engineer.Id, Revision = 1,
                Version = 3, Status = OnlineReportStatus.Approved, ContentJson = originalReport.ContentJson, CreatedAt = now });
            farm.Latitude = 10.8m;
            farm.Longitude = 106.7m;
            rental.Zones[1].CropFlexLimitVnd = 1_350_000;
            rental.SnapshotJson = JsonSerializer.Serialize(new { zones = new ApprovedRentalZone[]
            {
                new(Guid.NewGuid(), survey.Zones[1].Id, second.Name, 2, 720_000, 1_440_000,
                    new("STANDARD", 1, "Purchased", 1000, 5000, 3, 0, 450_000, 1_350_000, 0), [])
            } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var office = new SiteVisitOfficeLocation { Name = "Trụ sở", Latitude = 10.7m, Longitude = 106.6m };
            var type = new InventoryDeviceType { Sku = "B14-TEST", Title = "Thiết bị thử" };
            var import = new StockImport { ActorId = admin.Id, CreatedAt = now };
            var trip = new InstallationTrip { Job = job, Number = 1, TechnicianId = engineer.Id };
            db.AddRange(office, trip, type, import);
            await db.SaveChangesAsync();
            var product = new PublicContent { InventoryDeviceTypeId = type.Id, Kind = PublicContentKind.DEVICE, Sku = type.Sku,
                Title = type.Title, Published = true, AllowRental = true, Available = true, EstimatedMonthlyRentVnd = 960_000 };
            var line = new ProposalLine { Proposal = proposal, SurveyZone = survey.Zones[1], ProductName = "Thiết bị cũ",
                DeviceType = "Sensor", MonthlyRentVnd = 720_000, Quantity = 1 };
            var issued = new InventoryDevice { ProductId = type.Id, StockImportId = import.Id,
                DeviceCode = "B14-OLD", Status = InventoryDeviceStatus.Issued, ImportDate = SupplementRent.VietnamDate(now) };
            var available = new InventoryDevice { ProductId = type.Id, StockImportId = import.Id,
                DeviceCode = "B14-AVAILABLE", Status = InventoryDeviceStatus.Available, ImportDate = SupplementRent.VietnamDate(now) };
            var node = new SensorNode { ZoneId = second.Id, DeviceCode = "B14-FIXTURE-NODE", Name = "Sensor",
                Status = "ONLINE", CreatedAt = now };
            db.AddRange(product, line, issued, available, node);
            await db.SaveChangesAsync();
            var stockReport = new InstallationStockReport { Job = job, Hold = hold, TechnicianId = engineer.Id, Version = 1,
                TripId = trip.Id, Status = InstallationStockReportStatus.Approved };
            // The existing serial replaces one confirmed reservation.
            hold.Lines.Add(new RentalStockHoldLine { InventoryDeviceTypeId = type.Id, Quantity = 1, Sku = type.Sku });
            var setup = new InstallationDeviceSetup
            {
                StockSerial = new InstallationStockSerial { Report = stockReport, Device = issued, ProposalLineId = line.Id },
                TripId = trip.Id, ZoneId = second.Id, SensorNodeId = node.Id, ConfiguredAt = now,
                FunctionalCheck = true, Latitude = 10.8m, Longitude = 106.7m
            };
            rental.Zones[1].Serials.Add(new RentalInstalledSerial { Setup = setup });
            await db.SaveChangesAsync();
            var clock = new AdjustableClock(now);
            var rentalDevice = Assert.Single((await drafts.GetAsync(engineer.Id, conversionId, default)).Devices);
            Assert.Equal(720_000, rentalDevice.MonthlyRentVnd);
            var keep = new CropConversionPlanLine(rentalDevice.SetupId, CropConversionAction.Keep, null, 0, "Giữ nguyên");
            var replace = new CropConversionPlanLine(rentalDevice.SetupId, CropConversionAction.Replace, product.Id, 1, "Cảm biến mới");
            var add = new CropConversionPlanLine(null, CropConversionAction.Add, product.Id, 1, null);
            var when = SupplementRent.VietnamDate(now.AddDays(6));
            var ready = new CropConversionPreviewInput(when, $"SITE_OFFICE_{office.Id}", false, [replace]);
            var ownerActor = owner.Id;
            var adminActor = admin.Id;
            var engineerActor = engineer.Id;
            var mobile = new Gateway { Code = "B95-SHARED", Name = "Shared Gateway", GatewayType = "UAV_GATEWAY", Status = "ONLINE", CreatedAt = now };
            var stationary = new Gateway { Code = "B95-OTHER-ZONE", Name = "Sensor Gateway", GatewayType = "SENSOR_GATEWAY", Status = "ONLINE", CreatedAt = now };
            var otherNode = new SensorNode { ZoneId = first.Id, DeviceCode = "B95-OTHER-NODE", Name = "Sensor", Status = "ONLINE", CreatedAt = now };
            var shared = new GatewaySensorRegistration
            {
                UavGateway = mobile, SensorGateway = stationary, SensorNode = otherNode,
                RegisteredAt = now, RegisteredByUserId = adminActor
            };
            db.Add(shared);
            await db.SaveChangesAsync();
            setup.SensorNodeId = null;
            setup.GatewayId = mobile.Id;
            await db.SaveChangesAsync();
            foreach (var action in new[] { CropConversionAction.Remove, CropConversionAction.Replace, CropConversionAction.Relocate })
            {
                var affected = action == CropConversionAction.Replace ? replace : keep with { Action = action };
                var conflict = await Assert.ThrowsAsync<ConflictException>(() => RunAsync(repo =>
                    repo.PreviewAsync(engineerActor, conversionId, ready with { Lines = [affected] }, default)));
                Assert.Equal(CropConversionInstallation.SharedGatewayConflict, conflict.Message);
            }
            var candidate = (await RunAsync(repo => repo.GetAsync(ownerActor, conversionId, default))).Devices;
            Assert.Contains(candidate, device => device.SetupId == setup.Id);
            Assert.Null(await db.GatewaySensorRegistrations.Where(x => x.Id == shared.Id).Select(x => x.RevokedAt).SingleAsync());
            Assert.Equal(0, (await RunAsync(repo => repo.PreviewAsync(engineerActor, conversionId, ready with { Lines = [keep] }, default))).Cost.CustomerPayable);
            var previousEnd = rental.Zones[0].EndsAt;
            rental.Zones[0].EndsAt = now.AddSeconds(-1);
            await db.SaveChangesAsync();
            await RunAsync(repo => repo.PreviewAsync(engineerActor, conversionId, ready, default));
            rental.Zones[0].EndsAt = previousEnd;
            shared.RevokedAt = now;
            await db.SaveChangesAsync();
            await RunAsync(repo => repo.PreviewAsync(engineerActor, conversionId, ready, default));
            setup.GatewayId = null;
            setup.SensorNodeId = node.Id;
            await db.SaveChangesAsync();
            var inventory = seed.ServiceProvider.GetRequiredService<IInventoryRepository>();
            Assert.Contains(await inventory.ProductsAsync(true, default), item => item.Id == product.Id && item.AvailableQuantity == 1);
            foreach (var invalid in new[] { new[] { keep, keep }, [keep with { SetupId = -1 }], Array.Empty<CropConversionPlanLine>() })
                await Assert.ThrowsAsync<ConflictException>(() => RunAsync(repo => repo.SavePlanAsync(engineerActor, conversionId, new(0, ready with { Lines = invalid }), default)));
            await Assert.ThrowsAsync<BusinessRuleException>(() => RunAsync(repo => repo.SavePlanAsync(engineerActor, conversionId,
                new(0, ready with { Lines = [replace with { Quantity = 2 }] }), default)));
            var kept = await RunAsync(repo => repo.SavePlanAsync(engineerActor, conversionId, new(0, ready with { Lines = [keep] }), default));
            Assert.Equal(0, kept.Snapshot.Price.Cost.CustomerPayable);
            Assert.Equal(1, kept.Snapshot.CountAfter);
            var relocated = await RunAsync(repo => repo.PreviewAsync(engineerActor, conversionId,
                ready with { Lines = [keep with { Action = CropConversionAction.Relocate }] }, default));
            Assert.Equal(relocated.OldRentalVnd, relocated.NewRentalVnd);
            var removed = await RunAsync(repo => repo.PreviewAsync(engineerActor, conversionId,
                ready with { Lines = [keep with { Action = CropConversionAction.Remove }] }, default));
            Assert.Equal(0, removed.NewRentalVnd);
            Assert.Equal(0, removed.Cost.RentalDifference);
            var insufficient = await RunAsync(repo => repo.SavePlanAsync(engineerActor, conversionId, new(1, ready with { Lines = [replace, add] }), default));
            await MutateAsync(repo => repo.SubmitPlanAsync(engineerActor, conversionId, insufficient.Version, default));
            Assert.False(await db.Set<RentalStockHold>().AnyAsync(x => x.CropConversionId == conversionId));
            Assert.False(await db.Set<CropFlexAllocation>().AnyAsync(x => x.ConversionId == conversionId));
            await Assert.ThrowsAsync<ConflictException>(() => ReviewAsync(insufficient.Version, true));
            Assert.False(await db.Set<RentalStockHold>().AnyAsync(x => x.CropConversionId == conversionId));
            Assert.False(await db.Set<CropFlexAllocation>().AnyAsync(x => x.ConversionId == conversionId));
            Assert.False(await db.Set<CropConversionEstimate>().AnyAsync(x => x.ConversionId == conversionId));
            await ReviewAsync(insufficient.Version, false);
            var feasible = await RunAsync(repo => repo.SavePlanAsync(engineerActor, conversionId, new(2, ready), default));
            await MutateAsync(repo => repo.SubmitPlanAsync(engineerActor, conversionId, feasible.Version, default));
            product.EstimatedMonthlyRentVnd++;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<ConflictException>(() => ReviewAsync(feasible.Version, true));
            Assert.False(await db.Set<CropConversionEstimate>().AnyAsync(x => x.ConversionId == conversionId));
            product.EstimatedMonthlyRentVnd--;
            await db.SaveChangesAsync();
            await Task.WhenAll(ReviewAsync(feasible.Version, true), ReviewAsync(feasible.Version, true));
            var offer = (await RunAsync(repo => repo.GetAsync(ownerActor, conversionId, default))).Estimate!;
            Assert.True(offer.Snapshot.Plan.Price.Cost.SupportAmount > 0);
            Assert.Equal(TimeSpan.FromHours(48), offer.Snapshot.ExpiresAt - offer.Snapshot.CreatedAt);
            Assert.Equal(1, await db.Set<RentalStockHold>().CountAsync(x => x.CropConversionId == conversionId));
            Assert.Equal(1, await db.Set<CropFlexAllocation>().CountAsync(x => x.ConversionId == conversionId));
            Assert.DoesNotContain(await inventory.ProductsAsync(true, default), item => item.Id == product.Id);
            Assert.Contains(await inventory.ProductsAsync(false, default), item => item.Id == type.Id && item.AvailableQuantity == 0);
            using var publicClient = factory.CreateApiClient();
            var publicDevice = await JsonAsync(await publicClient.GetAsync("/api/public-devices/" + product.Id));
            Assert.Equal("OUT_OF_STOCK", publicDevice.GetProperty("supplyStatus").GetString());
            clock.Now = offer.Snapshot.ExpiresAt;
            var expiredConsent = new CropConversionEstimateConsent(offer.Version, offer.Sha256, true);
            await Task.WhenAll(MutateAsync(repo => repo.ExpireAsync(default)),
                Assert.ThrowsAsync<ConflictException>(() => MutateAsync(repo => repo.ConfirmEstimateAsync(ownerActor, conversionId, expiredConsent, default))));
            Assert.Equal("EstimateExpired", (await RunAsync(repo => repo.GetAsync(ownerActor, conversionId, default))).Request.Status);
            Assert.Equal(RentalStockHoldStatus.Released, await db.Set<RentalStockHold>().Where(x => x.CropConversionId == conversionId).Select(x => x.Status).SingleAsync());
            Assert.Equal(CropFlexAllocationStatus.Released, await db.Set<CropFlexAllocation>().Where(x => x.ConversionId == conversionId).Select(x => x.Status).SingleAsync());
            Assert.True(await db.Notifications.AnyAsync(x => x.UserId == ownerActor && x.Channel == NotificationChannel.WEB &&
                x.Subject == "Báo giá chuyển đổi đã hết hạn"));
            Assert.Contains(await inventory.ProductsAsync(true, default), item => item.Id == product.Id && item.AvailableQuantity == 1);
            await ReviewAsync(feasible.Version, true);
            var renewal = (await RunAsync(repo => repo.GetAsync(ownerActor, conversionId, default))).Estimate!;
            Assert.Equal(offer.Version + 1, renewal.Version);
            await Assert.ThrowsAsync<ConflictException>(() => MutateAsync(repo => repo.ConfirmEstimateAsync(ownerActor, conversionId, expiredConsent, default)));
            var renewedConsent = new CropConversionEstimateConsent(renewal.Version, renewal.Sha256, true);
            await Task.WhenAll(MutateAsync(repo => repo.ConfirmEstimateAsync(ownerActor, conversionId, renewedConsent, default)),
                MutateAsync(repo => repo.ConfirmEstimateAsync(ownerActor, conversionId, renewedConsent, default)));
            clock.Now = renewal.Snapshot.ExpiresAt.AddHours(1);
            await MutateAsync(repo => repo.ExpireAsync(default));
            var accepted = await RunAsync(repo => repo.GetAsync(ownerActor, conversionId, default));
            Assert.Equal("ReadyForFieldWork", accepted.Request.Status);
            var installation = await db.InstallationRequests.AsNoTracking().SingleAsync(x => x.Id == accepted.Estimate!.InstallationRequestId);
            Assert.Null(installation.ProposalId);
            Assert.NotNull(installation.CropConversionEstimateId);
            Assert.Equal(farm.Id, installation.FarmId);
            Assert.False(await db.InstallationJobs.AnyAsync(x => x.InstallationRequestId == installation.Id));
            var jobs = seed.ServiceProvider.GetRequiredService<IInstallationJobRepository>();
            var appointment = DateTimeOffset.UtcNow.AddHours(4);
            var tripPlan = await jobs.PreviewTripAsync(installation.Id, adminActor,
                new(ready.OfficeCode!, appointment, 30, 60), default);
            Assert.Equal(ready.OfficeCode, tripPlan.OfficeCode);
            Assert.Equal(appointment, tripPlan.AppointmentAt);
            Assert.True(tripPlan.EarliestDepartureAt < appointment && tripPlan.ExpectedCompletionAt < accepted.ExecutionDeadlineAt);
            await Assert.ThrowsAsync<ConflictException>(() => jobs.PreviewTripAsync(installation.Id, adminActor,
                new("WRONG", appointment, 30, 60), default));
            await Assert.ThrowsAsync<ConflictException>(() => jobs.PreviewTripAsync(installation.Id, adminActor,
                new(ready.OfficeCode!, accepted.ExecutionDeadlineAt!.Value, 30, 60), default));
            Assert.Equal(1, await db.Set<PayOsTransaction>().CountAsync());
            Assert.Equal(1, await db.Set<RentalStockHold>().CountAsync(x => x.CropConversionId == conversionId && x.Status == RentalStockHoldStatus.Confirmed));
            Assert.Equal(1, await db.Set<CropFlexAllocation>().CountAsync(x => x.ConversionId == conversionId && x.Status == CropFlexAllocationStatus.Held));
            await using (var issueScope = factory.Services.CreateAsyncScope())
            {
                var issueDb = issueScope.ServiceProvider.GetRequiredService<AppDbContext>();
                await using var tx = await issueDb.Database.BeginTransactionAsync();
                var cropHold = await issueDb.Set<RentalStockHold>().SingleAsync(h => h.CropConversionId == conversionId &&
                    h.Status == RentalStockHoldStatus.Confirmed);
                var issuedDevice = await issueDb.Set<InventoryDevice>().SingleAsync(d => d.Id == available.Id);
                var issuedJob = new InstallationJob { InstallationRequestId = installation.Id, TechnicianId = engineerActor,
                    CreatedAt = clock.Now, ScheduledAt = appointment, ScheduledEndAt = appointment.AddHours(2), Status = InstallationJobStatus.ACCEPTED };
                var stock = new InstallationStockReport { Job = issuedJob, HoldId = cropHold.Id, TechnicianId = engineerActor,
                    Version = 1, Status = InstallationStockReportStatus.Approved, ReviewedAt = clock.Now,
                    Serials = [new InstallationStockSerial { Device = issuedDevice, CropConversionLineNo = 1 }] };
                issuedDevice.Status = InventoryDeviceStatus.Issued;
                issueDb.Add(stock);
                await issueDb.SaveChangesAsync();
                Assert.False(await CropConversionInstallation.HasSharedGatewayAsync(issueDb, second.Id, [setup.Id], clock.Now, default));

                await issueDb.Set<ElectronicRentalZone>().Where(z => z.ZoneId == first.Id)
                    .ExecuteUpdateAsync(update => update.SetProperty(z => z.EndsAt, clock.Now.AddDays(3)));
                issueDb.Add(new GatewaySensorRegistration { UavGatewayId = mobile.Id, SensorGatewayId = stationary.Id,
                    SensorNodeId = otherNode.Id, RegisteredAt = clock.Now.AddSeconds(1), RegisteredByUserId = adminActor });
                var reading = new SensorReading
                {
                    SensorChannel = new SensorChannel { SensorNodeId = otherNode.Id, ChannelCode = "B14-TEMP",
                        SensorType = new SensorType { Code = "B14-TEMP", Name = "Temperature" } },
                    GatewayId = stationary.Id, Purpose = SensorReadingPurpose.Operational, SourceRecordKey = "B14-shared-gateway-history",
                    Value = 27.5m, MeasuredAt = clock.Now, CollectedAt = clock.Now, ReceivedAt = clock.Now,
                    HistoricalZoneId = first.Id, HistoricalFarmId = farm.Id, HistoricalOwnerId = ownerActor,
                    HistoricalSensorNodeId = otherNode.Id,
                };
                issueDb.SensorReadings.Add(reading);
                await issueDb.Set<InstallationDeviceSetup>().Where(s => s.Id == setup.Id)
                    .ExecuteUpdateAsync(update => update.SetProperty(s => s.GatewayId, mobile.Id).SetProperty(s => s.SensorNodeId, (int?)null));
                await issueDb.SaveChangesAsync();
                var otherAt = clock.Now.AddSeconds(2);
                var blocked = await Assert.ThrowsAsync<ConflictException>(() =>
                    CropConversionInstallation.RequireZoneEquipmentAsync(issueDb, second.Id, [setup.Id], otherAt, default));
                Assert.Equal(CropConversionInstallation.SharedGatewayConflict, blocked.Message);
                Assert.True(await issueDb.GatewaySensorRegistrations.AnyAsync(r => r.SensorNodeId == otherNode.Id && r.RevokedAt == null));
                var preserved = await issueDb.SensorReadings.AsNoTracking().SingleAsync(r => r.Id == reading.Id);
                Assert.Equal((first.Id, 27.5m), (preserved.HistoricalZoneId, preserved.Value));
                Assert.Equal(InventoryDeviceStatus.Issued, await issueDb.Set<InventoryDevice>().Where(d => d.Id == available.Id).Select(d => d.Status).SingleAsync());
                Assert.Equal(RentalStockHoldStatus.Confirmed, await issueDb.Set<RentalStockHold>().Where(h => h.Id == cropHold.Id).Select(h => h.Status).SingleAsync());
                Assert.Equal(1, await issueDb.Set<PayOsTransaction>().CountAsync());
                await tx.RollbackAsync();
            }
            clock.Now = accepted.ExecutionDeadlineAt!.Value;
            await MutateAsync(repo => repo.ExpireAsync(default));
            Assert.Equal("Cancelled", (await RunAsync(repo => repo.GetAsync(ownerActor, conversionId, default))).Request.Status);
            Assert.Equal(InstallationRequestStatus.CANCELLED, await db.InstallationRequests.Where(x => x.Id == installation.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(2, await db.Set<CropFlexAllocation>().CountAsync(x => x.ConversionId == conversionId && x.Status == CropFlexAllocationStatus.Released));
            Assert.Equal(2, await db.Set<RentalStockHold>().CountAsync(x => x.CropConversionId == conversionId && x.Status == RentalStockHoldStatus.Released));
            Assert.Equal(1, await db.Farms.CountAsync());
            Assert.Equal(2, await db.Zones.CountAsync());
            Assert.Equal(1, await db.RentalContracts.CountAsync());
            Assert.Equal(2, await db.Set<InventoryDevice>().CountAsync());

            var nextId = await RunAsync(repo => repo.CreateAsync(ownerActor, second.Id, new("Cải thìa", null, null), default));
            var next = await db.Set<CropConversion>().Include(x => x.Consultation).SingleAsync(x => x.Id == nextId);
            next.Status = CropConversionStatus.Planning;
            next.Consultation.EngineerId = engineerActor;
            next.Consultation.Status = ConsultationStatus.IN_PROGRESS;
            db.Add(new OnlineConsultationReport { ConsultationId = next.ConsultationId, EngineerId = engineerActor, Revision = 1,
                Version = 3, Status = OnlineReportStatus.Approved, ContentJson = originalReport.ContentJson, CreatedAt = clock.Now });
            var backupEngineer = new User { Email = "fallback-b14@example.com", FullName = "AE dự phòng",
                IsActive = true, CreatedAt = now, PasswordHash = "fixture-only", UserRoles = [new UserRole { RoleId = 4 }] };
            db.Add(backupEngineer);
            await db.SaveChangesAsync();
            var input = ready with { CompletionDate = SupplementRent.VietnamDate(clock.Now.AddDays(9)), Notes = "Nội dung nội bộ" };
            var plan1 = await RunAsync(repo => repo.SavePlanAsync(engineerActor, nextId, new(0, input), default));
            await MutateAsync(repo => repo.SubmitPlanAsync(engineerActor, nextId, plan1.Version, default));
            await MutateAsync(repo => repo.ReviewPlanAsync(adminActor, nextId, new(plan1.Version, true, null), default));
            var responseDetail = (await RunAsync(repo => repo.GetAsync(ownerActor, nextId, default))).Estimate!;
            Assert.Null(responseDetail.Snapshot.Plan.Input.Notes);
            var notices = await db.Notifications.Where(x => x.Subject == "Có báo giá dự kiến chuyển đổi cây trồng" &&
                x.Message.StartsWith("Mở yêu cầu chuyển đổi #" + nextId + " ")).AsNoTracking().ToArrayAsync();
            Assert.Single(notices);
            Assert.All(notices, x => { Assert.Equal(ownerActor, x.UserId); Assert.Equal(NotificationChannel.WEB, x.Channel); });
            var decline = new CropConversionEstimateDecline(responseDetail.Version, responseDetail.Sha256, "EQUIPMENT", "Cần đổi phương án");
            await Assert.ThrowsAsync<BusinessRuleException>(() => MutateAsync(repo => repo.DeclineEstimateAsync(ownerActor, nextId,
                decline with { Reason = "" }, default)));
            await Assert.ThrowsAsync<AccessDeniedException>(() => MutateAsync(repo => repo.DeclineEstimateAsync(engineerActor, nextId, decline, default)));
            await Task.WhenAll(MutateAsync(repo => repo.DeclineEstimateAsync(ownerActor, nextId, decline, default)),
                MutateAsync(repo => repo.DeclineEstimateAsync(ownerActor, nextId, decline, default)));
            Assert.Equal("EstimateDeclined", (await RunAsync(repo => repo.GetAsync(ownerActor, nextId, default))).Request.Status);
            await Assert.ThrowsAsync<ConflictException>(() => MutateAsync(repo => repo.ConfirmEstimateAsync(ownerActor, nextId,
                new(decline.Version, decline.Sha256, true), default)));
            Assert.False(await db.InstallationRequests.AnyAsync(x => x.CropConversionEstimate!.ConversionId == nextId));
            Assert.Equal(1, await db.Set<PayOsTransaction>().CountAsync());
            Assert.Equal(RentalStockHoldStatus.Released, await db.Set<RentalStockHold>().Where(x => x.CropConversionId == nextId).Select(x => x.Status).SingleAsync());
            Assert.Equal(CropFlexAllocationStatus.Released, await db.Set<CropFlexAllocation>().Where(x => x.ConversionId == nextId).Select(x => x.Status).SingleAsync());
            await Assert.ThrowsAsync<ConflictException>(() => RunAsync(repo => repo.CreateAsync(ownerActor, second.Id, new("Ngô", null, null), default)));
            var renewalInput = new CropConversionPlanDecision(plan1.Version, true, null, responseDetail.Version, input.CompletionDate.AddDays(1));
            var renewedPrice = await RunAsync(repo => repo.PreviewReissueAsync(adminActor, nextId, renewalInput, default));
            Assert.Equal(renewalInput.CompletionDate, renewedPrice.CompletionDate);
            available.Status = InventoryDeviceStatus.Damaged;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<ConflictException>(() => MutateAsync(repo => repo.ReviewPlanAsync(adminActor, nextId, renewalInput, default)));
            Assert.False(await db.Set<RentalStockHold>().AnyAsync(x => x.CropConversionId == nextId && x.Status != RentalStockHoldStatus.Released));
            available.Status = InventoryDeviceStatus.Available;
            await db.SaveChangesAsync();
            clock.Now = clock.Now.AddHours(1);
            await MutateAsync(repo => repo.ReviewPlanAsync(adminActor, nextId, renewalInput, default));
            var reissued = (await RunAsync(repo => repo.GetAsync(ownerActor, nextId, default))).Estimate!;
            Assert.Equal(responseDetail.Version + 1, reissued.Version);
            Assert.NotEqual(responseDetail.Sha256, reissued.Sha256);
            Assert.Equal(TimeSpan.FromHours(48), reissued.Snapshot.ExpiresAt - reissued.Snapshot.CreatedAt);
            await MutateAsync(repo => repo.DeclineEstimateAsync(ownerActor, nextId,
                decline with { Version = reissued.Version, Sha256 = reissued.Sha256 }, default));
            await MutateAsync(repo => repo.RequestReconsultationAsync(adminActor, nextId, new(reissued.Version, "Trao đổi lại SKU"), default));
            var leadId = next.ConsultationId;
            await WithAssignmentAsync(async service =>
            {
                var candidates = await service.ListAssignmentCandidatesAsync(leadId, default);
                Assert.Equal(engineerActor, candidates[0].Id);
                Assert.True(candidates[0].OriginalSurveyEngineer);
                await Assert.ThrowsAsync<ConflictException>(() => service.AssignAsync(leadId, adminActor, new(backupEngineer.Id), default));
            });
            await WithAssignmentAsync(service => service.AssignAsync(leadId, adminActor, new(engineerActor), default));
            await Assert.ThrowsAsync<ConflictException>(() => RunAsync(repo => repo.SavePlanAsync(engineerActor, nextId, new(plan1.Version, input), default)));
            await WithAssignmentAsync(service => service.RespondToAssignmentAsync(leadId, engineerActor,
                new(LastAssignment(), false, "Không thể tiếp nhận"), default));
            await WithAssignmentAsync(service => service.AssignAsync(leadId, adminActor, new(backupEngineer.Id), default));
            var fallbackAssignment = LastAssignment();
            await WithAssignmentAsync(service => service.RespondToAssignmentAsync(leadId, backupEngineer.Id,
                new(fallbackAssignment, true, null), default));
            var revised = await RunAsync(repo => repo.SavePlanAsync(backupEngineer.Id, nextId,
                new(plan1.Version, input with { Notes = "Đã trao đổi lại" }), default));
            await MutateAsync(repo => repo.SubmitPlanAsync(backupEngineer.Id, nextId, revised.Version, default));
            await MutateAsync(repo => repo.ReviewPlanAsync(adminActor, nextId, new(revised.Version, true, null), default));
            var revisedDetail = await RunAsync(repo => repo.GetAsync(adminActor, nextId, default));
            Assert.Equal(3, revisedDetail.EstimateHistory!.Length);
            Assert.Equal(2, revisedDetail.PlanHistory!.Length);
            Assert.Contains(revisedDetail.EstimateHistory!, x => x.Status == "Declined" && x.ResponseAction == "Reconsult");
            var latest = revisedDetail.Estimate!;
            var latestDecline = decline with { Version = latest.Version, Sha256 = latest.Sha256 };
            // Simultaneous expiry and a stale customer action can never re-open the offer.
            clock.Now = latest.Snapshot.ExpiresAt;
            await Task.WhenAll(MutateAsync(repo => repo.ExpireAsync(default)),
                Assert.ThrowsAsync<ConflictException>(() => MutateAsync(repo => repo.DeclineEstimateAsync(ownerActor, nextId, latestDecline, default))));
            await MutateAsync(repo => repo.ReviewPlanAsync(adminActor, nextId, new(revised.Version, true, null, latest.Version,
                SupplementRent.VietnamDate(clock.Now.AddDays(8))), default));
            var closing = (await RunAsync(repo => repo.GetAsync(ownerActor, nextId, default))).Estimate!;
            await MutateAsync(repo => repo.DeclineEstimateAsync(ownerActor, nextId,
                latestDecline with { Version = closing.Version, Sha256 = closing.Sha256 }, default));
            await MutateAsync(repo => repo.CancelAsync(adminActor, nextId, new("Khách không muốn tiếp tục", "EstimateDeclined", closing.Version), default));
            Assert.Equal("Closed", (await RunAsync(repo => repo.GetAsync(ownerActor, nextId, default))).Estimate!.ResponseAction);
            Assert.False(await db.Set<CropFlexAllocation>().AnyAsync(x => x.ConversionId == nextId && x.Status != CropFlexAllocationStatus.Released));
            Assert.Equal(1, await db.Set<PayOsTransaction>().CountAsync());

            var raceId = await RunAsync(repo => repo.CreateAsync(ownerActor, second.Id, new("Cây mới", null, null), default));
            var race = await db.Set<CropConversion>().Include(x => x.Consultation).SingleAsync(x => x.Id == raceId);
            race.Status = CropConversionStatus.Planning;
            race.Consultation.EngineerId = engineerActor;
            db.Add(new OnlineConsultationReport { ConsultationId = race.ConsultationId, EngineerId = engineerActor, Revision = 1,
                Version = 3, Status = OnlineReportStatus.Approved, ContentJson = originalReport.ContentJson, CreatedAt = clock.Now });
            await db.SaveChangesAsync();
            var racePlan = await RunAsync(repo => repo.SavePlanAsync(engineerActor, raceId,
                new(0, input with { CompletionDate = SupplementRent.VietnamDate(clock.Now.AddDays(6)) }), default));
            await MutateAsync(repo => repo.SubmitPlanAsync(engineerActor, raceId, racePlan.Version, default));
            await MutateAsync(repo => repo.ReviewPlanAsync(adminActor, raceId, new(racePlan.Version, true, null), default));
            var racingOffer = (await RunAsync(repo => repo.GetAsync(ownerActor, raceId, default))).Estimate!;
            var outcomes = await Task.WhenAll(
                RaceAsync(repo => repo.ConfirmEstimateAsync(ownerActor, raceId, new(racingOffer.Version, racingOffer.Sha256, true), default)),
                RaceAsync(repo => repo.DeclineEstimateAsync(ownerActor, raceId, new(racingOffer.Version, racingOffer.Sha256, "COST", "Chi phí cao"), default)),
                RaceAsync(repo => repo.CancelAsync(adminActor, raceId, new("Đóng báo giá", "EstimateOffered", racingOffer.Version), default)));
            Assert.Single(outcomes, success => success);
            var raceDetail = await RunAsync(repo => repo.GetAsync(ownerActor, raceId, default));
            var didAccept = raceDetail.Estimate!.Status == "Accepted";
            Assert.Equal(didAccept, await db.Set<RentalStockHold>().AnyAsync(x => x.CropConversionId == raceId && x.Status == RentalStockHoldStatus.Confirmed));
            Assert.Equal(didAccept, await db.Set<CropFlexAllocation>().AnyAsync(x => x.ConversionId == raceId && x.Status == CropFlexAllocationStatus.Held));
            await MutateAsync(repo => repo.CancelAsync(adminActor, raceId, new("Hoàn tất ca kiểm tra"), default));

            var staleId = await RunAsync(repo => repo.CreateAsync(ownerActor, second.Id, new("Khổ qua", null, null), default));
            var stale = await db.Set<CropConversion>().Include(x => x.Consultation).SingleAsync(x => x.Id == staleId);
            stale.Status = CropConversionStatus.Planning;
            stale.Consultation.EngineerId = engineerActor;
            db.Add(new OnlineConsultationReport { ConsultationId = stale.ConsultationId, EngineerId = engineerActor, Revision = 1,
                Version = 3, Status = OnlineReportStatus.Approved, ContentJson = originalReport.ContentJson, CreatedAt = clock.Now });
            await db.SaveChangesAsync();
            var stalePlan = await RunAsync(repo => repo.SavePlanAsync(engineerActor, staleId, new(0,
                input with { CompletionDate = SupplementRent.VietnamDate(clock.Now) }), default));
            await MutateAsync(repo => repo.SubmitPlanAsync(engineerActor, staleId, stalePlan.Version, default));
            await MutateAsync(repo => repo.ReviewPlanAsync(adminActor, staleId, new(stalePlan.Version, true, null), default));
            var staleOffer = (await RunAsync(repo => repo.GetAsync(ownerActor, staleId, default))).Estimate!;
            clock.Now = clock.Now.AddDays(1);
            Assert.True(clock.Now < staleOffer.Snapshot.ExpiresAt);
            await Assert.ThrowsAsync<ConflictException>(() => MutateAsync(repo => repo.ConfirmEstimateAsync(ownerActor, staleId,
                new(staleOffer.Version, staleOffer.Sha256, true), default)));
            Assert.Equal("EstimateOffered", (await RunAsync(repo => repo.GetAsync(ownerActor, staleId, default))).Request.Status);
            clock.Now = staleOffer.Snapshot.ExpiresAt;
            await MutateAsync(repo => repo.ExpireAsync(default));
            await MutateAsync(repo => repo.CancelAsync(adminActor, staleId, new("Đóng báo giá hết hạn"), default));

            var supplemental = new RentalSupplement { RentalZoneId = rental.Zones[1].Id, OwnerId = ownerActor,
                Status = RentalSupplementStatus.Activated, CreatedAt = start, ActivatedAt = start,
                Lines = [new RentalSupplementLine { Product = product, Quantity = 1 }] };
            var installReport = new InstallationReport { Job = job, Revision = 1, TechnicianId = engineerActor,
                CreatedAt = start, Approved = true };
            var acceptance = new InstallationAcceptance { Job = job, Report = installReport, ReportRevision = 1,
                OpenedAt = start, Outcome = InstallationAcceptanceOutcome.Accepted, DecidedAt = start, DecidedById = ownerActor };
            var newZone = new Zone { Farm = farm, Name = "Zone B13", CreatedAt = start };
            var expansionLead = new Consultation { Farm = farm, Owner = owner, CustomerName = owner.FullName,
                Status = ConsultationStatus.COMPLETED, CreatedAt = start };
            var expansionSurvey = new FarmSurvey { Consultation = expansionLead, Engineer = engineer,
                Revision = 1, CreatedAt = start, Zones = [new SurveyZone { Name = newZone.Name, Crop = "Ớt" }] };
            var expansionProposal = new DeviceProposal { Consultation = expansionLead, Survey = expansionSurvey,
                CreatedByUser = engineer, Revision = 1, CreatedAt = start, Status = ProposalStatus.SUBMITTED,
                Lines = [new ProposalLine { SurveyZone = expansionSurvey.Zones[0], DeviceType = "Cảm biến", ProductName = "Thiết bị B13",
                    Quantity = 1, MonthlyRentVnd = 410_000 }] };
            var expansion = new RentalZoneExpansion { Rental = rental, Zone = newZone, Consultation = expansionLead, Proposal = expansionProposal,
                ZoneName = newZone.Name, RequestedMonths = 1, CreatedAt = start, ActivatedAt = start, Status = ZoneExpansionStatus.Activated };
            var sensorType = new SensorType { Code = "TEST-B14", Name = "Đo thử" };
            var expansionNode = new SensorNode { Zone = newZone, DeviceCode = "NODE-B13", Name = "Node B13", Status = "ONLINE", CreatedAt = start };
            db.AddRange(supplemental, acceptance, expansion, sensorType, expansionNode);
            await db.SaveChangesAsync();
            var signedStart = SupplementRent.VietnamDate(start.AddDays(1));
            var monthly = 125_000m;
            var signed = new RentalSupplementRepository.FinalSnapshot(acceptance.Id, job.Id, rental.Id, second.Id, signedStart, end, 0,
                SupplementRent.Calculate(signedStart, SupplementRent.VietnamDate(end), monthly), [],
                [new(product.Id, "Thiết bị bổ sung đã ký", type.Sku, type.Id, 1, monthly, 1, 0, null)]);
            db.Add(new RentalSupplementFinalQuote { RequestId = supplemental.Id, Version = 1, AcceptanceId = acceptance.Id,
                RentDate = signedStart, ExpiresAt = start.AddDays(1), AcceptedAt = start, AcceptedById = ownerActor, ConfirmationPdf = [1],
                SnapshotJson = JsonSerializer.Serialize(signed, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
            var b11Channel = MakeChannel(node, "B11");
            var b12Channel = MakeChannel(node, "B12");
            var b13Channel = MakeChannel(expansionNode, "B13");
            db.AddRange(b11Channel, b12Channel, b13Channel);
            await db.SaveChangesAsync();
            setup.Channels.Add(new InstallationChannelBinding { SensorChannelId = b11Channel.Id });
            var b12Setup = MakeSetup(second.Id, node.Id, b12Channel.Id, "SERIAL-B12", null, supplemental.Lines[0].Id);
            var b13Setup = MakeSetup(newZone.Id, expansionNode.Id, b13Channel.Id, "SERIAL-B13", expansionProposal.Lines[0].Id, null);
            rental.Zones[1].Serials.Add(new RentalInstalledSerial { Setup = b12Setup, RentalSupplementId = supplemental.Id });
            var expansionEnd = end.AddDays(-4);
            db.Add(new ElectronicRentalZone { ElectronicRentalId = rental.Id, ZoneId = newZone.Id,
                SurveyZoneId = expansionSurvey.Zones[0].Id, StartsAt = start, EndsAt = expansionEnd, Months = 1,
                Serials = [new RentalInstalledSerial { Setup = b13Setup }] });
            await db.SaveChangesAsync();
            var originalDevices = (await RunAsync(repo => repo.EligibilityAsync(ownerActor, second.Id, default)))!.Devices;
            var expansionDevices = (await RunAsync(repo => repo.EligibilityAsync(ownerActor, newZone.Id, default)))!.Devices;
            Assert.Equal(2, originalDevices.Length);
            var fromB11 = Assert.Single(originalDevices, x => x.SetupId == setup.Id);
            var fromB12 = Assert.Single(originalDevices, x => x.SupplementId == supplemental.Id);
            var fromB13 = Assert.Single(expansionDevices);
            Assert.Equal(new[] { "B14-OLD", "SERIAL-B12", "SERIAL-B13" },
                new[] { fromB11.Serial, fromB12.Serial, fromB13.Serial }.Distinct().ToArray());
            Assert.All(originalDevices.Concat(expansionDevices), x => { Assert.Equal(type.Sku, x.Sku); Assert.Equal(rental.Id, x.RentalId); });
            Assert.Equal((720_000m, 125_000m, 410_000m), (fromB11.MonthlyRentVnd!.Value, fromB12.MonthlyRentVnd!.Value, fromB13.MonthlyRentVnd!.Value));
            Assert.Equal(expansion.Id, fromB13.ZoneExpansionId);
            Assert.Equal(expansionEnd.ToUnixTimeMilliseconds(), fromB13.EndsAt.ToUnixTimeMilliseconds());
            Assert.Equal(end.ToUnixTimeMilliseconds(), fromB12.EndsAt.ToUnixTimeMilliseconds());
            Assert.Equal(signedStart, SupplementRent.VietnamDate(fromB12.StartsAt));
            Assert.Equal((node.Id, b11Channel.Id), (fromB11.SensorNodeId!.Value, Assert.Single(fromB11.ChannelIds)));
            Assert.Equal((node.Id, b12Channel.Id), (fromB12.SensorNodeId!.Value, Assert.Single(fromB12.ChannelIds)));
            Assert.Equal((expansionNode.Id, b13Channel.Id), (fromB13.SensorNodeId!.Value, Assert.Single(fromB13.ChannelIds)));
            Assert.Equal((b13Setup.Latitude, b13Setup.Longitude), (fromB13.Latitude, fromB13.Longitude));
            await VerifyNetDifference(second.Id, originalDevices, end, 125_000m, 845_000m, 1_680_000m);
            await VerifyNetDifference(newZone.Id, expansionDevices, expansionEnd, 410_000m, 410_000m, 960_000m);

            SensorChannel MakeChannel(SensorNode sensor, string code) => new() { SensorNode = sensor,
                SensorType = sensorType, ChannelCode = code, CreatedAt = start };

            InstallationDeviceSetup MakeSetup(int zoneId, int sensor, int channel, string serial, int? proposalLine, int? supplementLine) =>
                new()
                {
                    StockSerial = new InstallationStockSerial
                    {
                        Report = stockReport, Device = new InventoryDevice { ProductId = type.Id, StockImportId = import.Id,
                            DeviceCode = serial, Status = InventoryDeviceStatus.Issued, ImportDate = signedStart },
                        ProposalLineId = proposalLine, RentalSupplementLineId = supplementLine
                    },
                    TripId = trip.Id, ZoneId = zoneId, SensorNodeId = sensor, ConfiguredAt = start, FunctionalCheck = true,
                    Latitude = 10.85m, Longitude = 106.75m, Channels = [new InstallationChannelBinding { SensorChannelId = channel }]
                };

            async Task VerifyNetDifference(int zone, CropConversionDevice[] devices, DateTimeOffset ends, decimal replacedUnit, decimal oldTotal, decimal newTotal)
            {
                var newConversion = await RunAsync(repo => repo.CreateAsync(ownerActor, zone, new("Cây thử mới", null, null), default));
                var item = await db.Set<CropConversion>().Include(x => x.Consultation).SingleAsync(x => x.Id == newConversion);
                item.Status = CropConversionStatus.Planning;
                item.Consultation.EngineerId = engineerActor;
                db.Add(new OnlineConsultationReport { ConsultationId = item.ConsultationId, EngineerId = engineerActor, Revision = 1,
                    Version = 3, Status = OnlineReportStatus.Approved, ContentJson = originalReport.ContentJson, CreatedAt = start });
                await db.SaveChangesAsync();
                var completes = SupplementRent.VietnamDate(clock.Now.AddDays(6));
                var replaces = Assert.Single(devices, x => x.MonthlyRentVnd == replacedUnit);
                var planLines = devices.Select(device => device.SetupId == replaces.SetupId
                    ? new CropConversionPlanLine(device.SetupId, CropConversionAction.Replace, product.Id, 1, null)
                    : new CropConversionPlanLine(device.SetupId, CropConversionAction.Keep, null, 0, null)).ToArray();
                var quotePrice = await RunAsync(repo => repo.PreviewAsync(engineerActor, newConversion, ready with { CompletionDate = completes, Lines = planLines }, default));
                var localEnd = SupplementRent.VietnamDate(ends);
                Assert.Equal(SupplementRent.Calculate(completes, localEnd, oldTotal).AmountVnd, quotePrice.OldRentalVnd);
                Assert.Equal(SupplementRent.Calculate(completes, localEnd, newTotal).AmountVnd, quotePrice.NewRentalVnd);
                Assert.Equal(quotePrice.NewRentalVnd - quotePrice.OldRentalVnd, quotePrice.Cost.RentalDifference);
            }

            int LastAssignment() => db.Set<ConsultationHistory>().AsNoTracking().Where(x => x.ConsultationId == leadId &&
                (x.Action == ConsultationAction.ASSIGNED || x.Action == ConsultationAction.REASSIGNED)).Max(x => x.Id);
            async Task<bool> RaceAsync(Func<CropConversionRepository, Task> action)
            {
                try { await MutateAsync(action); return true; }
                catch (ConflictException) { return false; }
            }
            async Task WithAssignmentAsync(Func<IConsultationRepository, Task> action)
            {
                await using var scope = factory.Services.CreateAsyncScope();
                await action(scope.ServiceProvider.GetRequiredService<IConsultationRepository>());
            }

            Task ReviewAsync(int version, bool approve) => MutateAsync(repo => repo.ReviewPlanAsync(adminActor, conversionId,
                new(version, approve, approve ? null : "Chờ đủ thiết bị"), default));
            async Task<T> RunAsync<T>(Func<CropConversionRepository, Task<T>> action)
            {
                await using var scope = factory.Services.CreateAsyncScope();
                return await action(ActivatorUtilities.CreateInstance<CropConversionRepository>(scope.ServiceProvider, clock, new FixedRoute()));
            }
            async Task MutateAsync(Func<CropConversionRepository, Task> action) => await RunAsync(async repo => { await action(repo); return true; });
        }

        async Task<HttpClient> LoginAsync(string email)
        {
            var client = factory.CreateApiClient();
            var login = await JsonAsync(await client.PostAsJsonAsync("/api/auth/login",
                new { email, password = "Test-password-123!" }));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
            return client;
        }

        static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
        {
            using (response)
            {
                var json = await response.Content.ReadAsStringAsync();
                Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {json}");
                using var document = JsonDocument.Parse(json);
                return document.RootElement.GetProperty("data").Clone();
            }
        }

        async Task<int?> TryCreateAsync(int zoneId)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            try
            {
                return await scope.ServiceProvider.GetRequiredService<ICropConversionRepository>()
                    .CreateAsync(owner.Id, zoneId, new("Dưa leo", null, "Fixture"), default);
            }
            catch (ConflictException)
            {
                return null;
            }
        }
    }

    private sealed class AdjustableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FixedRoute : ISiteVisitRoutingClient
    {
        public Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct) =>
            Task.FromResult(new SiteVisitRoute(50_000, 3_600));
    }

    [Fact]
    public async Task Preserves_schema_87_data_and_supports_down_migration()
    {
        const string baseline = "20261130232155_RentalZoneExpansions";
        const string migration = "20261201004004_CropConversion";
        await using var factory = new ApiFactory { InitialMigration = baseline };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrationCheckpoint.AssertAppliedAsync(db, 87);
        var users = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.Equal(1, await MigrationCheckpoint.InsertLegacyRentalTermsAsync(db, "Fixture B14", "Fixture", users[0]));
        var migrator = db.GetService<IMigrator>();
        var sql = migrator.GenerateScript(baseline, migration);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER TABLE", sql, StringComparison.OrdinalIgnoreCase);
        await migrator.MigrateAsync(migration);
        await MigrationCheckpoint.AssertAppliedAsync(db, 88);
        Assert.Equal(users, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Equal("Fixture B14", await db.Set<RentalTermsVersion>().Select(x => x.Company).SingleAsync());
        Assert.Equal(0, await db.Set<CropConversion>().CountAsync());
        Assert.Equal(0, await db.Set<CropFlexAllocation>().CountAsync());
        const string estimates = "20261201005745_CropConversionPlansAndEstimates";
        var estimatesSql = migrator.GenerateScript(migration, estimates);
        Assert.DoesNotContain("DROP TABLE", estimatesSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE FROM", estimatesSql, StringComparison.OrdinalIgnoreCase);
        await migrator.MigrateAsync(estimates);
        await MigrationCheckpoint.AssertAppliedAsync(db, 89);
        Assert.Equal(users, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Empty(await db.Set<CropConversionPlan>().ToArrayAsync());
        Assert.Equal(0, await db.Set<CropConversionEstimate>().CountAsync());
        const string responses = "20261201020122_CropConversionEstimateResponses";
        var responseSql = migrator.GenerateScript(estimates, responses);
        Assert.DoesNotContain("DROP TABLE", responseSql, StringComparison.OrdinalIgnoreCase);
        await migrator.MigrateAsync(responses);
        await MigrationCheckpoint.AssertAppliedAsync(db, 90);
        using var client = factory.CreateApiClient();
        using var response = await client.GetAsync("/api/crop-conversions");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        const string phaseOne = "20261206191635_B95CropConversionResult";
        const string phaseTwo = "20261206194525_B95CropConversionSettlement";
        await migrator.MigrateAsync(phaseOne);
        await migrator.MigrateAsync(phaseTwo);
        Assert.Empty(await db.Set<CropConversionSettlement>().AsNoTracking().ToArrayAsync());
        await migrator.MigrateAsync(phaseOne);
        Assert.Equal(users, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        await migrator.MigrateAsync(baseline);
        await MigrationCheckpoint.AssertAppliedAsync(db, 87);
        Assert.Equal("Fixture B14", await db.Set<RentalTermsVersion>().Select(x => x.Company).SingleAsync());
    }
}

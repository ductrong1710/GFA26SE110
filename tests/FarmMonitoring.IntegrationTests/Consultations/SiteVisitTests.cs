using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class SiteVisitTests : IAsyncLifetime
{
    // Other workflows persist offices in the shared fixture. Each visit test owns its office catalog.
    private readonly ApiFactory factory = new();

    public Task InitializeAsync() => factory.InitializeAsync();
    public Task DisposeAsync() => factory.DisposeAsync().AsTask();

    private const string Office = "OFFICE_1";
    private const string Maps = "https://maps.app.goo.gl/example";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
    private static async Task<JsonElement> Data(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(response.StatusCode == status, $"Expected {status}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private string? isolatedEngineerEmail;

    private async Task<HttpClient> Login(string email)
    {
        if (email == "engineer@example.com")
        {
            if (isolatedEngineerEmail == null)
            {
                using var admin = await Login("admin@example.com");
                isolatedEngineerEmail = await ConsultationTestAssignment.CreateEngineerAsync(factory, admin);
            }
            email = isolatedEngineerEmail;
        }
        var client = factory.CreateApiClient();
        var auth = await Data(client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        return client;
    }

    private async Task<string> Lead(string? channel, bool assign = true)
    {
        using var visitor = factory.CreateApiClient();
        var receipt = await Data(visitor.PostAsJsonAsync("/api/consultations", new
        {
            customerName = "Site visit customer", phone = "0901234567", email = "visitor@example.com",
            farmLocation = "Can Tho", farmArea = 4, cropType = "Coffee", preferredChannel = channel ?? "ONLINE",
            content = "Please call", serviceNeed = "Sensor monitoring"
        }));
        Assert.False(receipt.TryGetProperty("payment", out _));
        var id = receipt.GetProperty("id").GetInt32();
        var path = $"/api/consultations/{id}";

        // These compatibility cases exercise requests created before the intake workflow changed.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Consultations.Where(x => x.Id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(x => x.PreferredChannel, (string?)null)
            .SetProperty(x => x.Channel, channel));
        if (assign)
        {
            using var admin = await Login("admin@example.com");
            using var engineer = await Login("engineer@example.com");
            await ConsultationTestAssignment.AssignAsync(admin, engineer, path);
        }
        return path;
    }

    private static Task<HttpResponseMessage> Survey(HttpClient engineer, string lead) => engineer.PostAsJsonAsync(lead + "/surveys",
        new { expectedRevision = 0, farmName = "Garden", farmLocation = "Can Tho", monitoringNeeds = "Moisture", zones = new[] { new { name = "North", installationLocation = "Edge" } } });

    private static Task<HttpResponseMessage> Preview(HttpClient user,string path, decimal km) =>
        user.PostAsJsonAsync(path + "/fee-preview", new { officeCode = Office, distanceKm = km });

    private async Task<HttpResponseMessage> Proposal(HttpClient user, string path, int revision, decimal km, string version,
        long? manual = null, string? reason = null, string? officeCode = null, DateTimeOffset? proposedAt = null,
        string? channel = null, string? changeReason = null, long? amountVnd = null, bool staleVersion = false, int processingVersion = 0)
    {
        using var routed = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<ISiteVisitRoutingClient>(new FixedRoute(km * 1000, 3600, km * 1000))));
        using var engineer = routed.CreateClient();
        engineer.DefaultRequestHeaders.Authorization = user.DefaultRequestHeaders.Authorization;
        int? fixtureOfficeId = null;
        if (officeCode is null)
        {
            using var admin = await Login("admin@example.com");
            var office = await Data(admin.PostAsJsonAsync("/api/site-visit-offices", new
            {
                name = $"Site visit fixture {Guid.NewGuid():N}", mapsUrl = "https://maps.google.com/?q=10.1,105.1"
            }));
            officeCode = office.GetProperty("code").GetString();
            fixtureOfficeId = office.GetProperty("id").GetInt32();
        }
        try
        {
            var destination = new SiteVisitCoordinates(10.25m, 106.75m);
            using var preview = await engineer.PostAsJsonAsync(path + "/fee-preview", new { officeCode, destination });
            var quote = preview.IsSuccessStatusCode ? await Data(Task.FromResult(preview)) : default;
            Guid? quoteId = quote.ValueKind == JsonValueKind.Object ? quote.GetProperty("quoteId").GetGuid() : null;
            return await engineer.PostAsJsonAsync(path + "/proposals", new
            {
                expectedRevision = revision, expectedProcessingVersion = processingVersion, officeCode, destination, quoteId, channel, reason = changeReason,
                proposedAt = proposedAt ?? DateTimeOffset.UtcNow.AddDays(4),
                pricingVersion = staleVersion || quoteId is null ? version : Version(quote),
                surveyDurationMinutes = 60, gardenAddress = "Test farm", manualAmountVnd = manual, manualReason = reason, amountVnd
            });
        }
        finally
        {
            if (fixtureOfficeId is int id)
            {
                await using var scope = factory.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<FarmMonitoring.Domain.Entities.SiteVisitOfficeLocation>()
                    .Where(x => x.Id == id).ExecuteDeleteAsync();
            }
        }
    }

    private static Task<HttpResponseMessage> Review(HttpClient admin,string path,int rev,bool approve,string? reason=null) =>
        admin.PostAsJsonAsync(path + "/review", new { expectedRevision = rev, decision = approve ? "APPROVE":"RETURN", reason });


    private static Task<HttpResponseMessage> Schedule(HttpClient admin,string path,int rev) =>
        admin.PostAsJsonAsync(path + "/schedule", new { expectedRevision = rev });

    private static Task<HttpResponseMessage> Depart(HttpClient engineer, string path, int rev) =>
        engineer.PostAsJsonAsync(path + "/depart", new { expectedRevision = rev });

    private static Task<HttpResponseMessage> Arrive(HttpClient engineer, string path, int rev, string[]? images) =>
        engineer.PostAsJsonAsync(path + "/arrive", new { expectedRevision = rev,
            images = images?.Select(dataBase64 => new { contentType = "image/png", dataBase64 }).ToArray() });

    private static Task<HttpResponseMessage> StartSurvey(HttpClient engineer, string path, int rev) =>
        engineer.PostAsJsonAsync(path + "/start-survey", new { expectedRevision = rev });

    private async Task<string> ScheduledFreeVisit(HttpClient engineer, HttpClient admin)
    {
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var preview = await Data(Preview(engineer, path, 5m));
        await Data(Proposal(engineer, path, 0, 5m, Version(preview)));
        await Data(Review(admin, path, 1, true));
        return path;
    }

    private async Task<string> ScheduledPaidVisit(HttpClient engineer, HttpClient admin, bool departureTimePassed = true)
    {
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var preview = await Data(Preview(engineer, path, 45m));
        await Data(Proposal(engineer, path, 0, 45m, Version(preview)));
        await Data(Review(admin, path, 1, true));
        var consultationId = int.Parse(lead.Split('/')[3]);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var proposal = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>()
                .Include(x => x.Payment)
                .SingleAsync(x => x.ConsultationId == consultationId && x.Revision == 1);
            db.Set<FarmMonitoring.Domain.Entities.SiteVisitPayment>().Add(new()
            {
                ProposalId = proposal.Id, PaidAmountVnd = proposal.AmountVnd, PaidAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                VerifiedAt = DateTimeOffset.UtcNow, Reference = "ISOLATED-INTEGRATION-FIXTURE", Source = "PAYOS"
            });
            await db.SaveChangesAsync();
        }
        await Data(Schedule(admin, path, 1));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTimeOffset.UtcNow;
            var proposal = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>()
                .Include(x => x.Payment)
                .SingleAsync(x => x.ConsultationId == consultationId && x.Revision == 1);
            var workStartAt = departureTimePassed ? now.AddMinutes(-1) : now.AddHours(1);
            proposal.DrivingDurationSeconds = 3600;
            proposal.PreparationDurationSeconds = 7200;
            proposal.ProposedAt = workStartAt.AddHours(3);
            proposal.ExpectedReturnAt = proposal.ProposedAt.Value.AddMinutes(proposal.SurveyDurationMinutes!.Value)
                .AddSeconds((double)proposal.ReturnDurationSeconds!.Value);
            proposal.WorkStartAt = workStartAt;
            proposal.PaymentDeadlineAt = workStartAt;
            proposal.Payment!.PaidAt = departureTimePassed ? workStartAt.AddMinutes(-1) : now.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        return path;
    }

    private static string Version(JsonElement preview) => preview.GetProperty("pricingVersion").GetString()!;

    private static async Task OneTransition(Func<Task<HttpResponseMessage>> post)
    {
        var responses = await Task.WhenAll(post(),post());
        try {
            Assert.Single(responses,r=>r.IsSuccessStatusCode);
            Assert.Single(responses,r=>r.StatusCode==HttpStatusCode.Conflict);
        } finally { foreach(var r in responses) r.Dispose(); }
    }

    [Fact]
    public async Task Upgrade_preserves_existing_consultation_without_inventing_channel_or_fees()
    {
        await using var previous = new ApiFactory { SeedAccounts=false,InitialMigration="20261104011126_AdminReviewedDossierCustomer" };
        await previous.InitializeAsync();
        await using var scope = previous.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO consultations (customer_name,phone,farm_location,service_need,content,status,created_at)
            VALUES ('Historical garden','0901234567','Can Tho','Survey','Contact customer','NEW',now());
            """);
        await db.GetService<IMigrator>().MigrateAsync();
        var lead = await db.Consultations.SingleAsync();
        Assert.Null(lead.Channel);
        Assert.Equal("Historical garden",lead.CustomerName);
        Assert.False(await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().AnyAsync());
        Assert.False(await db.Set<FarmMonitoring.Domain.Entities.SiteVisitPayment>().AnyAsync());
    }

    [Fact]
    public async Task Routed_proposal_uses_provider_distance_and_persists_confirmed_days()
    {
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        var path = await Lead("ON_SITE") + "/site-visit";
        var provider = new FixedRoute();
        using var routed = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["SiteVisitLeadTime:Enabled"] = "true" }));
            builder.ConfigureServices(services => services.AddSingleton<ISiteVisitRoutingClient>(provider));
        });
        using var routedAdmin = routed.CreateClient();
        using var routedEngineer = routed.CreateClient();
        routedAdmin.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
        routedEngineer.DefaultRequestHeaders.Authorization = engineer.DefaultRequestHeaders.Authorization;
        var office = await Data(routedAdmin.PostAsJsonAsync("/api/site-visit-offices", new
        {
            name = "Trụ sở tuyến thử", mapsUrl = "https://maps.google.com/?q=10.1,105.1"
        }));
        var officeCode = office.GetProperty("code").GetString();
        try
        {
            var destination = new SiteVisitCoordinates(10.25m, 106.75m);
            var preview = await Data(routedEngineer.PostAsJsonAsync(path + "/fee-preview", new { officeCode, destination }));
            Assert.Equal(200300, preview.GetProperty("amountVnd").GetInt64());
            var baseQuoteId = preview.GetProperty("quoteId").GetGuid();
            var adjustment = new { distanceKm = 39.999m, durationSeconds = 60, source = "CUSTOMER", reason = "Đường xe vào vườn" };
            foreach (var invalid in new[] { new SiteVisitCoordinates(91m, 106m), new SiteVisitCoordinates(10.1m, 105.1m) })
                await Expect(HttpStatusCode.BadRequest, routedEngineer.PostAsJsonAsync(path + "/fee-preview",
                    new { officeCode, destination = invalid }));
            foreach (var invalid in new[]
            {
                adjustment with { source = "" },
                adjustment with { reason = "" },
                adjustment with { distanceKm = -1m }
            })
                await Expect(HttpStatusCode.BadRequest, routedEngineer.PostAsJsonAsync(path + "/fee-preview",
                    new { officeCode, destination, baseQuoteId, adjustment = invalid }));
            var adjusted = await Data(routedEngineer.PostAsJsonAsync(path + "/fee-preview", new { officeCode, destination, baseQuoteId, adjustment }));
            Assert.Equal(0, adjusted.GetProperty("amountVnd").GetInt64());
            var restored = await Data(routedEngineer.PostAsJsonAsync(path + "/fee-preview", new { officeCode, destination, baseQuoteId }));
            Assert.Equal(200300, restored.GetProperty("amountVnd").GetInt64());
            await Expect(HttpStatusCode.BadRequest, routedEngineer.PostAsJsonAsync(path + "/proposals", new
            {
                expectedRevision = 0, officeCode, destination, quoteId = restored.GetProperty("quoteId").GetGuid(),
                preparationHours = 168,
                proposedAt = DateTimeOffset.UtcNow.AddDays(1), pricingVersion = Version(restored)
            }));
            await Expect(HttpStatusCode.Conflict, routedEngineer.PostAsJsonAsync(path + "/fee-preview",
                new { officeCode, destination = new SiteVisitCoordinates(10.26m, 106.75m), baseQuoteId, adjustment }));
            var proposedAt = DateTimeOffset.UtcNow.AddDays(10);
            await Expect(HttpStatusCode.BadRequest, routedEngineer.PostAsJsonAsync(path + "/proposals", new
            {
                expectedRevision = 0, officeCode, destination, quoteId = adjusted.GetProperty("quoteId").GetGuid(),
                preparationHours = 5.5m, surveyDurationMinutes = 180, proposedAt, pricingVersion = Version(adjusted),
                manualAmountVnd = 1
            }));
            Assert.Equal(0, (await Data(routedEngineer.GetAsync(path))).GetProperty("revision").GetInt32());
            await Expect(HttpStatusCode.BadRequest, routedEngineer.PostAsJsonAsync(path + "/proposals", new
            {
                expectedRevision = 0, officeCode, destination, quoteId = adjusted.GetProperty("quoteId").GetGuid(),
                preparationDuration = "05.60", surveyDuration = "0300", proposedAt, pricingVersion = Version(adjusted)
            }));
            var state = await Data(routedEngineer.PostAsJsonAsync(path + "/proposals", new
            {
                expectedRevision = 0, officeCode, destination, quoteId = adjusted.GetProperty("quoteId").GetGuid(),
                preparationDuration = "05.30", surveyDuration = "0300", proposedAt, pricingVersion = Version(adjusted)
            }));
            var report = state.GetProperty("current");
            Assert.Equal(100100m, report.GetProperty("routeDistanceMeters").GetDecimal());
            Assert.Equal(32400m, report.GetProperty("drivingDurationSeconds").GetDecimal());
            Assert.Equal(19800m, report.GetProperty("preparationDurationSeconds").GetDecimal());
            Assert.Equal(180, report.GetProperty("surveyDurationMinutes").GetInt32());
            Assert.Equal(JsonValueKind.Null, report.GetProperty("preparationReason").ValueKind);
            Assert.Equal(proposedAt.AddHours(-14.5), report.GetProperty("workStartAt").GetDateTimeOffset());
            Assert.Equal(proposedAt.AddHours(12), report.GetProperty("expectedReturnAt").GetDateTimeOffset());
            Assert.Equal(JsonValueKind.Null, report.GetProperty("paymentDeadlineAt").ValueKind);
            var saved = (await Data(routedAdmin.GetAsync(path))).GetProperty("current");
            Assert.Equal(0, saved.GetProperty("amountVnd").GetInt64());
            Assert.Equal(200300, saved.GetProperty("route").GetProperty("systemAmountVnd").GetInt64());
            Assert.Equal(39999m, saved.GetProperty("route").GetProperty("appliedDistanceMeters").GetDecimal());
            Assert.Equal(2, saved.GetProperty("route").GetProperty("systemRoute").GetProperty("geometry").GetArrayLength());
            Assert.Equal(2, provider.Calls);
            var fallbackPath = await Lead("ON_SITE") + "/site-visit";
            await Expect(HttpStatusCode.Conflict, routedEngineer.PostAsJsonAsync(fallbackPath + "/fee-preview",
                new { officeCode, destination, baseQuoteId, adjustment }));
            var noRoute = new SiteVisitCoordinates(12m, 106.75m);
            var unavailable = await Data(routedEngineer.PostAsJsonAsync(fallbackPath + "/fee-preview",
                new { officeCode, destination = noRoute }));
            Assert.Equal("ROUTE_UNAVAILABLE", unavailable.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, unavailable.GetProperty("amountVnd").ValueKind);
            var manual = await Data(routedEngineer.PostAsJsonAsync(fallbackPath + "/fee-preview",
                new { officeCode, destination = noRoute, baseQuoteId = unavailable.GetProperty("quoteId").GetGuid(),
                    adjustment = adjustment with { distanceKm = 100.1m } }));
            Assert.Equal(200300, manual.GetProperty("amountVnd").GetInt64());
            Assert.Equal(JsonValueKind.Null, manual.GetProperty("route").GetProperty("systemRoute").ValueKind);
            Assert.Equal(4, provider.Calls);
        }
        finally
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var officeId = office.GetProperty("id").GetInt32();
            await db.Set<FarmMonitoring.Domain.Entities.SiteVisitOfficeLocation>().Where(x => x.Id == officeId).ExecuteDeleteAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Paid_route_checkout_and_reconciliation_keep_the_approved_fee(bool returnRouteUnavailable)
    {
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var payOs = new IsolatedPayOs();
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["SiteVisitLeadTime:Enabled"] = "true" }));
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IPayOsClient>(payOs);
                services.AddSingleton<ISiteVisitRoutingClient>(new FixedRoute(50_000m, 3_600m));
            });
        });
        using var operatorClient = app.CreateClient();
        using var ae = app.CreateClient();
        operatorClient.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
        ae.DefaultRequestHeaders.Authorization = engineer.DefaultRequestHeaders.Authorization;
        var office = await Data(operatorClient.PostAsJsonAsync("/api/site-visit-offices", new
        {
            name = "Paid route fixture", mapsUrl = "https://maps.google.com/?q=10.1,105.1"
        }));
        var anotherOffice = await Data(operatorClient.PostAsJsonAsync("/api/site-visit-offices", new
        {
            name = "Other paid route fixture", mapsUrl = "https://maps.google.com/?q=10.2,105.2"
        }));
        try
        {
            var officeCode = office.GetProperty("code").GetString();
            var destination = new SiteVisitCoordinates(10.25m, 106.75m);
            if (returnRouteUnavailable)
            {
                using var badReturn = await ae.PostAsJsonAsync(path + "/fee-preview",
                    new { officeCode, destination = new SiteVisitCoordinates(13m, 106.75m) });
                Assert.Equal(HttpStatusCode.BadRequest, badReturn.StatusCode);
                var error = await badReturn.Content.ReadFromJsonAsync<JsonElement>();
                var message = error.GetProperty("message").GetString();
                Assert.Contains("trang trại về trụ sở", message);
                Assert.Equal(message, Assert.Single(error.GetProperty("errors").EnumerateArray()).GetProperty("message").GetString());
                Assert.False(error.TryGetProperty("quoteId", out _));
                var manualDestination = new SiteVisitCoordinates(15m, 106.75m);
                var outboundUnavailable = await Data(ae.PostAsJsonAsync(path + "/fee-preview",
                    new { officeCode, destination = manualDestination }));
                Assert.Equal("ROUTE_UNAVAILABLE", outboundUnavailable.GetProperty("status").GetString());
                using var adjustedReturn = await ae.PostAsJsonAsync(path + "/fee-preview", new
                {
                    officeCode, destination = manualDestination,
                    baseQuoteId = outboundUnavailable.GetProperty("quoteId").GetGuid(),
                    adjustment = new { distanceKm = 50, durationSeconds = 3600, source = "CUSTOMER", reason = "Test fallback" }
                });
                Assert.Equal(HttpStatusCode.BadRequest, adjustedReturn.StatusCode);
                var adjustedError = await adjustedReturn.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(message, adjustedError.GetProperty("message").GetString());
                Assert.False(adjustedError.TryGetProperty("quoteId", out _));
                var unchanged = await Data(ae.GetAsync(path));
                Assert.Equal(0, unchanged.GetProperty("revision").GetInt32());
                Assert.Equal(0, unchanged.GetProperty("processingVersion").GetInt32());
                Assert.Equal(JsonValueKind.Null, unchanged.GetProperty("current").ValueKind);
                var recovered = await Data(ae.PostAsJsonAsync(path + "/fee-preview", new { officeCode, destination }));
                Assert.Equal("CALCULATED", recovered.GetProperty("status").GetString());
                Assert.Equal(100_000, recovered.GetProperty("amountVnd").GetInt64());
                return;
            }
            var proposedAt = DateTimeOffset.UtcNow.AddDays(5);
            Task<JsonElement> Quote() => Data(ae.PostAsJsonAsync(path + "/fee-preview", new { officeCode, destination }));
            object Submission(Guid quoteId, string? version) => new
            {
                expectedRevision = 0, officeCode, destination, quoteId, pricingVersion = version,
                preparationHours = 1, surveyDurationMinutes = 60, proposedAt, gardenAddress = "Test farm"
            };

            const System.Reflection.BindingFlags fields =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var quotes = app.Services.GetRequiredService<ISiteVisitRouteQuotes>();
            var cache = Assert.IsType<Microsoft.Extensions.Caching.Memory.MemoryCache>(
                quotes.GetType().GetField("cache", fields)!.GetValue(quotes));
            var cacheOptions = Assert.IsType<Microsoft.Extensions.Caching.Memory.MemoryCacheOptions>(
                cache.GetType().GetField("_options", fields)!.GetValue(cache));
            var clock = new QuoteCacheClock();
            cacheOptions.Clock = clock;
            var quote = await Quote();
            Assert.Equal(100_000, quote.GetProperty("amountVnd").GetInt64());
            Assert.Equal(50_000m, quote.GetProperty("routeDistanceMeters").GetDecimal());
            await Expect(HttpStatusCode.Conflict, ae.PostAsJsonAsync(path + "/proposals", Submission(Guid.NewGuid(), Version(quote))));
            Assert.Equal(0, (await Data(ae.GetAsync(path))).GetProperty("revision").GetInt32());
            var baseQuoteId = quote.GetProperty("quoteId").GetGuid();
            var adjustment = new { source = "CUSTOMER", reason = "Test route", distanceKm = 50m };
            async Task RejectedQuote(HttpClient actor, string? selectedOffice)
            {
                using var rejected = await actor.PostAsJsonAsync(path + "/fee-preview",
                    new { officeCode = selectedOffice, destination, baseQuoteId, adjustment });
                Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
                Assert.Contains("Kết quả tuyến đường đã thay đổi hoặc hết hạn",
                    (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
            }

            await RejectedQuote(ae, anotherOffice.GetProperty("code").GetString());
            using var secondEngineer = await Login(await ConsultationTestAssignment.CreateEngineerAsync(factory, admin));
            using var routedSecondEngineer = app.CreateClient();
            routedSecondEngineer.DefaultRequestHeaders.Authorization = secondEngineer.DefaultRequestHeaders.Authorization;
            await using (var fixtureScope = factory.Services.CreateAsyncScope())
            {
                var fixtureDb = fixtureScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var fixtureId = int.Parse(lead.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
                var fixtureLead = fixtureDb.Consultations.Where(row => row.Id == fixtureId);
                var firstEngineerId = await ConsultationTestAssignment.EngineerIdAsync(engineer);
                var secondEngineerId = await ConsultationTestAssignment.EngineerIdAsync(secondEngineer);
                await fixtureLead.ExecuteUpdateAsync(set => set.SetProperty(row => row.EngineerId, secondEngineerId));
                await RejectedQuote(routedSecondEngineer, officeCode);
                await fixtureLead.ExecuteUpdateAsync(set => set.SetProperty(row => row.EngineerId, firstEngineerId));
                var selection = new FarmMonitoring.Domain.Entities.ConsultationHistory
                {
                    ConsultationId = fixtureId, UserId = firstEngineerId,
                    Action = FarmMonitoring.Domain.Entities.ConsultationAction.PROCESSING_CHANNEL_SELECTED,
                    Status = FarmMonitoring.Domain.Entities.ConsultationStatus.IN_PROGRESS,
                    Notes = "ON_SITE", CreatedAt = DateTimeOffset.UtcNow
                };
                fixtureDb.Add(selection);
                await fixtureDb.SaveChangesAsync();
                await RejectedQuote(ae, officeCode);
                Assert.Equal(1, (await Data(ae.GetAsync(path))).GetProperty("processingVersion").GetInt32());
                fixtureDb.Remove(selection);
                await fixtureDb.SaveChangesAsync();
            }
            var timedOut = await Data(ae.PostAsJsonAsync(path + "/fee-preview",
                new { officeCode, destination = new SiteVisitCoordinates(14m, 106.75m) }));
            Assert.Equal("ROUTE_UNAVAILABLE", timedOut.GetProperty("status").GetString());
            Assert.Contains("quá thời gian", timedOut.GetProperty("routeError").GetString());
            Assert.Equal(JsonValueKind.Null, timedOut.GetProperty("amountVnd").ValueKind);


            clock.UtcNow = clock.UtcNow.AddMinutes(29).AddSeconds(59);
            Assert.NotNull(quotes.Find(baseQuoteId));
            clock.UtcNow = clock.UtcNow.AddSeconds(1);
            await RejectedQuote(ae, officeCode);
            Assert.Equal(0, (await Data(ae.GetAsync(path))).GetProperty("revision").GetInt32());
            var fresh = await Quote();
            Assert.NotEqual(quote.GetProperty("quoteId").GetGuid(), fresh.GetProperty("quoteId").GetGuid());
            var proposal = (await Data(ae.PostAsJsonAsync(path + "/proposals",
                Submission(fresh.GetProperty("quoteId").GetGuid(), Version(fresh))))).GetProperty("current");
            baseQuoteId = fresh.GetProperty("quoteId").GetGuid();
            Assert.NotNull(quotes.Find(baseQuoteId));
            await RejectedQuote(ae, officeCode);
            var snapshot = proposal.GetProperty("route");
            Assert.Equal(50_000m, snapshot.GetProperty("appliedDistanceMeters").GetDecimal());
            Assert.Equal("ROAD-40-65-100-v3", proposal.GetProperty("tariffVersion").GetString());

            Task<HttpResponseMessage> Checkout() => operatorClient.PostAsJsonAsync(path + "/payments/payos/checkout",
                new { expectedRevision = 1 });
            await Expect(HttpStatusCode.Conflict, Checkout());
            Assert.Empty(payOs.Amounts);
            await Data(Review(operatorClient, path, 1, true));
            await Expect(HttpStatusCode.Conflict, Schedule(operatorClient, path, 1));

            async Task<long> NewOrder()
            {
                var order = await Data(Checkout());
                return order.GetProperty("orderCode").GetInt64();
            }
            async Task<JsonElement> Reconcile(long order, string status, long amount = 0)
            {
                payOs.Status = status;
                payOs.AmountPaid = amount;
                return await Data(operatorClient.PostAsJsonAsync($"/api/payments/payos/{order}/reconcile", new { }));
            }

            payOs.RejectNextLink = true;
            await Expect(HttpStatusCode.InternalServerError, Checkout());
            Assert.Equal(100_000, Assert.Single(payOs.Amounts));
            var afterRejection = (await Data(operatorClient.GetAsync(path))).GetProperty("current");
            Assert.Equal(100_000, afterRejection.GetProperty("amountVnd").GetInt64());
            Assert.Equal(1, afterRejection.GetProperty("revision").GetInt32());
            Assert.Equal(JsonValueKind.Null, afterRejection.GetProperty("payment").ValueKind);
            Assert.Equal(snapshot.GetRawText(), afterRejection.GetProperty("route").GetRawText());
            var rejectedAttempt = afterRejection.GetProperty("payOs");
            Assert.Equal("RECONCILIATION_REQUIRED", rejectedAttempt.GetProperty("status").GetString());
            await Expect(HttpStatusCode.Conflict, Checkout());
            Assert.Equal("FAILED", (await Reconcile(rejectedAttempt.GetProperty("orderCode").GetInt64(), "Failed"))
                .GetProperty("status").GetString());
            var cancelled = await NewOrder();
            Assert.Equal(cancelled, await NewOrder());
            Assert.Equal(2, payOs.Amounts.Count);
            Assert.Equal("FAILED", (await Reconcile(cancelled, "Cancelled")).GetProperty("status").GetString());
            var paid = await NewOrder();
            using var visitor = app.CreateClient();
            const string webhook = "/api/payments/payos/webhook";
            await Expect(HttpStatusCode.BadRequest, visitor.PostAsJsonAsync(webhook, new { signature = "invalid" }));
            await Expect(HttpStatusCode.OK, visitor.PostAsJsonAsync(webhook,
                payOs.Verified(long.MaxValue, 100_000)));
            await Expect(HttpStatusCode.OK, visitor.PostAsJsonAsync(webhook, payOs.Verified(paid, 99_999)));
            var awaiting = await Data(operatorClient.GetAsync($"/api/payments/payos/{paid}"));
            Assert.Equal("RECONCILIATION_REQUIRED", awaiting.GetProperty("status").GetString());
            await Expect(HttpStatusCode.Conflict, Checkout());
            await Expect(HttpStatusCode.Conflict, Schedule(operatorClient, path, 1));

            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var consultationId = int.Parse(lead.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
            var rows = db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().AsNoTracking()
                .Where(row => row.ConsultationId == consultationId);
            var persisted = await rows.SingleAsync();
            var receipts = db.Set<FarmMonitoring.Domain.Entities.SiteVisitPayment>().AsNoTracking()
                .Where(payment => payment.ProposalId == persisted.Id);
            Assert.Empty(await receipts.ToListAsync());

            Assert.Equal("SUCCEEDED", (await Reconcile(paid, "Paid", 100_000)).GetProperty("status").GetString());
            await Expect(HttpStatusCode.OK, visitor.PostAsJsonAsync(webhook, payOs.Verified(paid, 100_000)));
            var scheduled = (await Data(operatorClient.GetAsync(path))).GetProperty("current");
            Assert.Equal("WAITING_DEPARTURE", scheduled.GetProperty("workStatus").GetString());
            await Expect(HttpStatusCode.Conflict, Schedule(operatorClient, path, 1));
            Assert.Equal(100_000, scheduled.GetProperty("amountVnd").GetInt64());
            Assert.Equal(snapshot.GetRawText(), scheduled.GetProperty("route").GetRawText());
            Assert.Equal(1, scheduled.GetProperty("revision").GetInt32());
            Assert.NotEqual(JsonValueKind.Null, scheduled.GetProperty("scheduledAt").ValueKind);
            Assert.All(payOs.Amounts, amount => Assert.Equal(100_000, amount));
            var receipt = Assert.Single(await receipts.ToListAsync());
            Assert.Equal(100_000, receipt.PaidAmountVnd);
            var orders = await db.Set<FarmMonitoring.Domain.Entities.PayOsTransaction>().AsNoTracking()
                .Where(order => order.ProposalId == persisted.Id).ToListAsync();
            Assert.Equal(3, orders.Count);
            var succeeded = Assert.Single(orders, order => order.Status == "SUCCEEDED");
            Assert.Equal(succeeded.Id, receipt.PayOsTransactionId);
            Assert.Equal(100_000, succeeded.AmountVnd);
            Assert.Equal(persisted.RouteSnapshotJson, (await rows.SingleAsync()).RouteSnapshotJson);

            var contact = $"/api/mf01/schedules/survey/{consultationId}/confirm";
            var links = payOs.Amounts.Count;
            var confirmed = ae.PostAsJsonAsync(contact, new { expectedRevision = 1, expectedEventId = 0,
                outcome = "AGREED", appointmentAt = persisted.ProposedAt!.Value.AddDays(2) });
            await Task.WhenAll(confirmed, Expect(HttpStatusCode.OK, visitor.PostAsJsonAsync(webhook, payOs.Verified(paid, 100_000))));
            await Data(confirmed);
            var replacement = await rows.SingleAsync(p => p.Revision == 2);
            Assert.Equal(persisted.Id, replacement.InheritedPaymentProposalId);
            Assert.Equal(persisted.PricingSnapshotJson, replacement.PricingSnapshotJson);
            Assert.Equal(succeeded.Id, (await receipts.SingleAsync()).PayOsTransactionId);
            Assert.Equal(links, payOs.Amounts.Count);
        }
        finally
        {
            await using var cleanup = factory.Services.CreateAsyncScope();
            var cleanupDb = cleanup.ServiceProvider.GetRequiredService<AppDbContext>();
            var officeId = office.GetProperty("id").GetInt32();
            var otherId = anotherOffice.GetProperty("id").GetInt32();
            await cleanupDb.Set<FarmMonitoring.Domain.Entities.SiteVisitOfficeLocation>()
                .Where(row => row.Id == officeId || row.Id == otherId).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Calendar_blocks_same_engineer_across_Vietnam_midnight_but_not_other_engineers()
    {
        using var admin = await Login("admin@example.com");
        using var ae = await Login("engineer@example.com");
        var first = await Lead("ON_SITE");
        var overlapping = await Lead("ON_SITE");
        var separateDay = await Lead("ON_SITE");
        var sameDay = await Lead("ON_SITE");
        var localDay = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(10);
        var appointment = new DateTimeOffset(localDay.AddHours(23), TimeSpan.FromHours(7)).ToUniversalTime();

        async Task<HttpResponseMessage> Submit(HttpClient engineer, string path, DateTimeOffset at)
        {
            var visit = path + "/site-visit";
            var fee = await Data(Preview(engineer, visit, 1));
            return await Proposal(engineer, visit, 0, 1, Version(fee), proposedAt: at);
        }

        await Data(Submit(ae, first, appointment));
        await Data(Review(admin, first + "/site-visit", 1, true));
        var firstId = int.Parse(first.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstVisit = db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(p => p.ConsultationId == firstId);
        await firstVisit.ExecuteUpdateAsync(set => set
            .SetProperty(p => p.WorkStartAt, appointment.AddHours(-1))
            .SetProperty(p => p.ExpectedReturnAt, appointment.AddHours(2)));
        await Expect(HttpStatusCode.Conflict, Submit(ae, sameDay, appointment.AddHours(-8)));

        using var blocked = await Submit(ae, overlapping, appointment.AddHours(1));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("đã có lịch công tác", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(0, (await Data(ae.GetAsync(overlapping + "/site-visit"))).GetProperty("revision").GetInt32());

        isolatedEngineerEmail = await ConsultationTestAssignment.CreateEngineerAsync(factory, admin);
        using var another = await Login(isolatedEngineerEmail);
        var independent = await Lead("ON_SITE");
        await Data(Submit(another, independent, appointment.AddHours(1)));

        await firstVisit.ExecuteUpdateAsync(set => set
            .SetProperty(p => p.WorkStatus, "COMPLETED")
            .SetProperty(p => p.DepartedAt, appointment.AddHours(-1))
            .SetProperty(p => p.ReturnStartedAt, appointment.AddMinutes(10))
            .SetProperty(p => p.ReturnedAt, appointment.AddMinutes(30)));
        await Expect(HttpStatusCode.Conflict, Submit(ae, sameDay, appointment.AddHours(-8)));
        await Data(Submit(ae, separateDay, appointment.AddDays(2)));
        var nextPath = separateDay + "/site-visit";
        await Data(Review(admin, nextPath, 1, true));
        var now = DateTimeOffset.UtcNow;
        var nextId = int.Parse(separateDay.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
        var nextVisit = db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(p => p.ConsultationId == nextId);
        await nextVisit.ExecuteUpdateAsync(set => set
            .SetProperty(p => p.WorkStartAt, now.AddMinutes(-5))
            .SetProperty(p => p.ProposedAt, now.AddHours(1))
            .SetProperty(p => p.ExpectedReturnAt, now.AddHours(4)));
        await firstVisit.ExecuteUpdateAsync(set => set
            .SetProperty(p => p.WorkStatus, "RETURNING")
            .SetProperty(p => p.DepartedAt, now.AddDays(-2))
            .SetProperty(p => p.ReturnStartedAt, now.AddDays(-1))
            .SetProperty(p => p.ReturnedAt, (DateTimeOffset?)null));
        await Expect(HttpStatusCode.Conflict, Depart(ae, nextPath, 1));
        await scope.ServiceProvider.GetRequiredService<ISiteVisitRepository>().MarkOverdueVisitsAsync(default);
        Assert.NotNull(await nextVisit.Select(p => p.AffectedAt).SingleAsync());
        await Expect(HttpStatusCode.Conflict, Depart(ae, nextPath, 1));
    }


    [Fact]
    public async Task B911_simultaneous_onsite_proposals_for_an_engineer_reserve_only_one_visit()
    {
        using var engineer = await Login("engineer@example.com");
        var first = await Lead("ON_SITE") + "/site-visit";
        var second = await Lead("ON_SITE") + "/site-visit";
        var day = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(10);
        var morning = new DateTimeOffset(day.AddHours(9), TimeSpan.FromHours(7)).ToUniversalTime();
        var firstFee = Version(await Data(Preview(engineer, first, 1)));
        var secondFee = Version(await Data(Preview(engineer, second, 1)));

        var responses = await Task.WhenAll(
            Proposal(engineer, first, 0, 1, firstFee, proposedAt: morning),
            Proposal(engineer, second, 0, 1, secondFee, proposedAt: morning.AddHours(6)));
        Assert.Single(responses, response => response.IsSuccessStatusCode);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        foreach (var response in responses) response.Dispose();

        var firstView = await Data(engineer.GetAsync(first));
        var secondView = await Data(engineer.GetAsync(second));
        Assert.Equal(new[] { 0, 1 }, new[] { firstView.GetProperty("revision").GetInt32(),
            secondView.GetProperty("revision").GetInt32() }.Order().ToArray());
    }

    [Theory]
    [InlineData("PENDING", "Expired")]
    [InlineData("RECONCILIATION_REQUIRED", "Failed")]
    public async Task Rescheduling_waits_for_payos_reconciliation_then_keeps_price_and_history(string state, string providerState)
    {
        using var admin = await Login("admin@example.com");
        using var ae = await Login("engineer@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        await Data(Proposal(ae, path, 0, 50, ""));
        await Data(Review(admin, path, 1, true));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IPayOsRepository>();
        var leadId = int.Parse(lead.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
        var adminId = await ConsultationTestAssignment.EngineerIdAsync(admin);
        var now = DateTimeOffset.UtcNow;
        var orderCode = now.ToUnixTimeMilliseconds() * 1000 + Random.Shared.Next(1000);
        var original = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().SingleAsync(p => p.ConsultationId == leadId);
        original.DrivingDurationSeconds = 3600;
        original.PaymentDeadlineAt = now.AddHours(1);
        original.PayOsTransactions.Add(new()
        {
            OrderCode = orderCode, AmountVnd = original.AmountVnd, CreatedBy = adminId,
            PaymentLinkId = $"test-reschedule-{orderCode}", CheckoutUrl = "https://checkout.invalid/test",
            Status = state, CreatedAt = now.AddMinutes(-2), ExpiresAt = now.AddMinutes(30)
        });
        await db.SaveChangesAsync();

        Task<HttpResponseMessage> RequestReschedule() =>
            admin.PostAsJsonAsync(path + "/review", new { expectedRevision = 1, decision = "REQUEST_RESCHEDULE" });
        using (var validSchedule = await RequestReschedule())
        {
            Assert.Equal(HttpStatusCode.Conflict, validSchedule.StatusCode);
            Assert.Contains("không còn đủ điều kiện giữ lịch",
                (await validSchedule.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        }

        original.ProposedAt = now.AddMinutes(-5);
        original.PaymentDeadlineAt = now.AddMinutes(-10);
        original.PayOsTransactions.Single().ExpiresAt = now.AddMinutes(-1);
        await db.SaveChangesAsync();
        using (var blocked = await RequestReschedule())
        {
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Contains("đối soát đơn PayOS",
                (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        }
        Assert.Equal(1, (await Data(ae.GetAsync(path))).GetProperty("revision").GetInt32());

        await repository.ApplyReconciliationAsync(orderCode, new(providerState, 0, $"test-reschedule-{orderCode}", "", ""), now, default);
        await Data(RequestReschedule());
        var rescheduled = await Data(ae.PostAsJsonAsync(path + "/proposals", new
        {
            expectedRevision = 1, proposedAt = now.AddDays(7), surveyDurationMinutes = 60
        }));
        var current = rescheduled.GetProperty("current");
        Assert.Equal(2, current.GetProperty("revision").GetInt32());
        Assert.Equal(100_000, current.GetProperty("amountVnd").GetInt64());
        Assert.Equal(original.TariffVersion, current.GetProperty("tariffVersion").GetString());
        Assert.Equal(50m, current.GetProperty("distanceKm").GetDecimal());
        Assert.Contains(rescheduled.GetProperty("history").EnumerateArray(), prior => prior.GetProperty("revision").GetInt32() == 1);
        await Data(Review(admin, path, 2, true));
        var (replacement, created) = await repository.ReserveAsync(leadId, 2, adminId, now, default);
        Assert.True(created);
        Assert.NotEqual(orderCode, replacement.OrderCode);
        Assert.Equal(100_000, replacement.AmountVnd);
        var persisted = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().AsNoTracking()
            .Include(p => p.PayOsTransactions).Include(p => p.Payment)
            .Where(p => p.ConsultationId == leadId).OrderBy(p => p.Revision).ToArrayAsync();
        Assert.Equal(2, persisted.Length);
        Assert.Equal(providerState == "Expired" ? "EXPIRED" : "FAILED", persisted[0].PayOsTransactions.Single().Status);
        Assert.Equal(replacement.OrderCode, persisted[1].PayOsTransactions.Single().OrderCode);
        Assert.All(persisted, p => Assert.Null(p.Payment));
    }

    [Fact]
    public async Task Site_visit_protected_endpoints_reject_unrelated_roles_without_creating_a_revision()
    {
        using var admin = await Login("admin@example.com");
        using var assigned = await Login("engineer@example.com");
        using var unassigned = await Login(await ConsultationTestAssignment.CreateEngineerAsync(factory, admin));
        using var owner = await Login("owner@example.com");
        using var guest = factory.CreateApiClient();
        var technicianEmail = $"site-technician-{Guid.NewGuid():N}@example.com";
        await Data(factory.CreateFixtureUserAsync(admin, new
        {
            email = technicianEmail, fullName = "Test technician", password = "Test-password-123!", roles = new[] { "Technician" }
        }));
        using var technician = await Login(technicianEmail);
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var payload = new { expectedRevision = 1, expectedVersion = 1, decision = "APPROVE",
            officeCode = Office, distanceKm = 50, mapsUrl = Maps, name = "Blocked test office" };

        await Data(admin.GetAsync("/api/site-visit-offices"));
        await Data(assigned.GetAsync(path));
        await Data(admin.GetAsync(path));
        foreach (var (actor, status) in new[]
        {
            (unassigned, HttpStatusCode.Forbidden), (owner, HttpStatusCode.Forbidden),
            (technician, HttpStatusCode.Forbidden), (guest, HttpStatusCode.Unauthorized)
        })
        {
            await Expect(status, actor.GetAsync(lead));
            await Expect(status, actor.GetAsync(path));
            await Expect(status, actor.GetAsync(lead + "/online-report"));
            foreach (var action in new[] { "/fee-preview", "/proposals", "/depart", "/arrive", "/start-survey" })
                await Expect(status, actor.PostAsJsonAsync(path + action, payload));
            await Expect(status, actor.PostAsJsonAsync(lead + "/online-report/submit", payload));
        }
        foreach (var (actor, status) in new[]
        {
            (assigned, HttpStatusCode.Forbidden), (unassigned, HttpStatusCode.Forbidden),
            (owner, HttpStatusCode.Forbidden), (technician, HttpStatusCode.Forbidden), (guest, HttpStatusCode.Unauthorized)
        })
        {
            await Expect(status, actor.GetAsync("/api/site-visit-offices"));
            await Expect(status, actor.PostAsJsonAsync("/api/site-visit-offices", payload));
            await Expect(status, actor.PutAsJsonAsync("/api/site-visit-offices/1", payload));
            foreach (var action in new[] { "/review", "/payments/confirm", "/payments/payos/checkout", "/schedule" })
                await Expect(status, actor.PostAsJsonAsync(path + action, payload));
            await Expect(status, actor.PostAsJsonAsync(lead + "/online-report/review", payload));
        }
        var adjustment = new { officeCode = Office, destination = new SiteVisitCoordinates(10.25m, 106.75m),
            baseQuoteId = Guid.NewGuid(), adjustment = new { distanceKm = 50, source = "CUSTOMER", reason = "Test" } };
        foreach (var actor in new[] { admin, unassigned, technician, owner })
            await Expect(HttpStatusCode.Forbidden, actor.PostAsJsonAsync(path + "/fee-preview", adjustment));
        await Expect(HttpStatusCode.Unauthorized, guest.PostAsJsonAsync(path + "/fee-preview", adjustment));

        var reschedule = new { expectedRevision = 1, decision = "REQUEST_RESCHEDULE" };
        foreach (var actor in new[] { assigned, unassigned, technician, owner })
            await Expect(HttpStatusCode.Forbidden, actor.PostAsJsonAsync(path + "/review", reschedule));
        await Expect(HttpStatusCode.Unauthorized, guest.PostAsJsonAsync(path + "/review", reschedule));

        Assert.Equal(0, (await Data(admin.GetAsync(path))).GetProperty("revision").GetInt32());
        Assert.Empty((await Data(admin.GetAsync(lead + "/online-report"))).EnumerateArray());
    }



    [Fact]
    public async Task Return_distance_is_not_added_to_the_tariff()
    {
        using var admin = await Login("admin@example.com");
        using var ae = await Login("engineer@example.com");
        var path = await Lead("ON_SITE") + "/site-visit";
        var office = await Data(admin.PostAsJsonAsync("/api/site-visit-offices",
            new { name = "Directional fixture", mapsUrl = "https://maps.google.com/?q=10.1,105.1" }));
        try
        {
            using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ISiteVisitRoutingClient>(new FixedRoute(120_000m, 3600m, 125_000m))));
            using var engineer = app.CreateClient();
            engineer.DefaultRequestHeaders.Authorization = ae.DefaultRequestHeaders.Authorization;
            var quote = await Data(engineer.PostAsJsonAsync(path + "/fee-preview", new
            {
                officeCode = office.GetProperty("code").GetString(),
                destination = new SiteVisitCoordinates(10.25m, 106.75m)
            }));
            Assert.Equal(260_000, quote.GetProperty("amountVnd").GetInt64());
            Assert.Equal(120_000, quote.GetProperty("route").GetProperty("appliedDistanceMeters").GetDecimal());
            Assert.Equal(7200, quote.GetProperty("route").GetProperty("returnDurationSeconds").GetDecimal());
        }
        finally
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var id = office.GetProperty("id").GetInt32();
            await db.Set<FarmMonitoring.Domain.Entities.SiteVisitOfficeLocation>().Where(row => row.Id == id).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Travel_fee_versions_reject_stale_quotes_and_keep_submitted_prices()
    {
        const string policyPath = "/api/admin/travel-fee-policies";
        using var admin = await Login("admin@example.com");
        using var ae = await Login("engineer@example.com");
        using var owner = await Login("owner@example.com");
        using var guest = factory.CreateApiClient();
        var path = await Lead("ON_SITE") + "/site-visit";
        var original = await Data(admin.GetAsync(policyPath + "/current"));
        var id = original.GetProperty("id").GetInt32();
        object Update(int expected, decimal first = 30, decimal second = 60, decimal third = 100,
            long fee = 120_000, long baseFee = 250_000, long rate = 4000) => new
        {
            expectedVersion = expected, freeBelowKm = first, firstTierThroughKm = second, baseThroughKm = third,
            firstTierVnd = fee, baseVnd = baseFee, extraVndPerKm = rate, changeReason = "Integration fixture"
        };

        var technicianEmail = $"tariff-technician-{Guid.NewGuid():N}@example.com";
        await Data(factory.CreateFixtureUserAsync(admin, new
        {
            email = technicianEmail, fullName = "Travel fee fixture", password = "Test-password-123!", roles = new[] { "Technician" }
        }));
        using var technician = await Login(technicianEmail);
        foreach (var actor in new[] { ae, owner, technician })
        {
            await Expect(HttpStatusCode.Forbidden, actor.GetAsync(policyPath));
            await Expect(HttpStatusCode.Forbidden, actor.PutAsJsonAsync(policyPath + "/current", Update(id)));
        }
        await Expect(HttpStatusCode.Unauthorized, guest.GetAsync(policyPath));
        await Expect(HttpStatusCode.Unauthorized, guest.PutAsJsonAsync(policyPath + "/current", Update(id)));
        foreach (var invalid in new[]
        {
            Update(id, first: 0), Update(id, second: 30), Update(id, third: 60),
            Update(id, fee: -1), Update(id, baseFee: 100_000), Update(id, rate: long.MaxValue),
            Update(id, rate: 1_000_000_000)
        })
            await Expect(HttpStatusCode.BadRequest, admin.PutAsJsonAsync(policyPath + "/current", invalid));
        Assert.Equal(id, (await Data(admin.GetAsync(policyPath + "/current"))).GetProperty("id").GetInt32());

        var stale = await Data(Preview(ae, path, 50));
        Assert.Equal(100_000, stale.GetProperty("amountVnd").GetInt64());
        using var first = await admin.PutAsJsonAsync(policyPath + "/current", Update(id));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var published = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var changed = published.GetProperty("id").GetInt32();
        Assert.Equal(id + 1, changed);
        try
        {
            await Expect(HttpStatusCode.Conflict, admin.PutAsJsonAsync(policyPath + "/current", Update(id)));
            var noChange = await Data(admin.PutAsJsonAsync(policyPath + "/current", Update(changed)));
            Assert.Equal(changed, noChange.GetProperty("id").GetInt32());
            await Expect(HttpStatusCode.Conflict, Proposal(ae, path, 0, 50, Version(stale), staleVersion: true));
            Assert.Equal(0, (await Data(ae.GetAsync(path))).GetProperty("revision").GetInt32());

            var fresh = await Data(Preview(ae, path, 50));
            Assert.Equal(120_000, fresh.GetProperty("amountVnd").GetInt64());
            var over = await Data(Preview(ae, path, 125.1m));
            Assert.Equal(350_400, over.GetProperty("amountVnd").GetInt64());
            var saved = (await Data(Proposal(ae, path, 0, 50, Version(fresh)))).GetProperty("current");
            Assert.Equal(120_000, saved.GetProperty("amountVnd").GetInt64());
            Assert.Equal(50_000, saved.GetProperty("pricingSnapshot").GetProperty("appliedDistanceMeters").GetDecimal());
            Assert.Equal(120_000, saved.GetProperty("breakdown").GetProperty("totalVnd").GetInt64());
            var history = await Data(admin.GetAsync(policyPath));
            Assert.Equal(changed, history[0].GetProperty("id").GetInt32());
            Assert.Equal(id, history[1].GetProperty("id").GetInt32());

            var returnedPath = await Lead("ON_SITE") + "/site-visit";
            var earlier = await Data(Preview(ae, returnedPath, 50));
            var returnedAt = DateTimeOffset.UtcNow.AddDays(15);
            Task<HttpResponseMessage> SendReturned(int revision, JsonElement quote) =>
                Proposal(ae, returnedPath, revision, 50, Version(quote), proposedAt: returnedAt);
            await Data(SendReturned(0, earlier));
            await Data(Review(admin, returnedPath, 1, false, "Quote again"));

            var otherEmail = $"tariff-admin-{Guid.NewGuid():N}@example.com";
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var role = await db.Set<FarmMonitoring.Domain.Entities.Role>().SingleAsync(row => row.Name == "FarmAdministrator");
                var user = new FarmMonitoring.Domain.Entities.User { Email = otherEmail, FullName = "Tariff test admin",
                    CreatedAt = DateTimeOffset.UtcNow, IsActive = true };
                user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(user, "Test-password-123!");
                user.UserRoles.Add(new() { RoleId = role.Id });
                db.Add(user);
                await db.SaveChangesAsync();
            }
            using var secondAdmin = await Login(otherEmail);
            var outcomes = await Task.WhenAll(
                admin.PutAsJsonAsync(policyPath + "/current", Update(changed, fee: 130_000)),
                secondAdmin.PutAsJsonAsync(policyPath + "/current", Update(changed, fee: 140_000)));
            Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.Conflict);
            foreach (var response in outcomes) response.Dispose();
            var approved = (await Data(Review(admin, path, 1, true))).GetProperty("current");
            Assert.Equal(120_000, approved.GetProperty("amountVnd").GetInt64());
            Assert.Equal(saved.GetProperty("pricingSnapshot").GetRawText(), approved.GetProperty("pricingSnapshot").GetRawText());
            var repriced = await Data(Preview(ae, returnedPath, 50));
            var replacement = (await Data(SendReturned(1, repriced))).GetProperty("current");
            var newAmount = replacement.GetProperty("amountVnd").GetInt64();
            Assert.Contains(newAmount, new long[] { 130_000, 140_000 });
            Assert.NotEqual(earlier.GetProperty("tariff").GetProperty("version").GetString(), replacement.GetProperty("tariffVersion").GetString());
        }
        finally
        {
            // Remove only versions created by this fixture from the shared test database.
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<FarmMonitoring.Domain.Entities.TravelFeePolicyVersion>().Where(row => row.Id > id).ExecuteDeleteAsync();
        }
    }



    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Travel_fee_publish_and_proposal_serialize_at_the_database(bool adminFirst, bool failFirst)
    {
        const string policies = "/api/admin/travel-fee-policies/current";
        const long gateKey = 47102202;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = timeout.Token;
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        var path = await Lead("ON_SITE") + "/site-visit";
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<ISiteVisitRoutingClient>(new FixedRoute(50_000m, 3600m, 55_000m))));
        using var ae = app.CreateClient();
        ae.DefaultRequestHeaders.Authorization = engineer.DefaultRequestHeaders.Authorization;
        var office = await Data(admin.PostAsJsonAsync("/api/site-visit-offices",
            new { name = "Concurrency fixture", mapsUrl = "https://maps.google.com/?q=10.1,105.1" }));
        var officeCode = office.GetProperty("code").GetString();
        var destination = new SiteVisitCoordinates(10.25m, 106.75m);
        var original = await Data(admin.GetAsync(policies, ct));
        var version = original.GetProperty("id").GetInt32();
        var quote = await Data(ae.PostAsJsonAsync(path + "/fee-preview", new { officeCode, destination }, ct));
        Assert.Equal(1, version);
        Assert.Equal(100_000, quote.GetProperty("amountVnd").GetInt64());

        Task<HttpResponseMessage> Publish() => admin.PutAsJsonAsync(policies, new
        {
            expectedVersion = version, freeBelowKm = 40, firstTierThroughKm = 65, baseThroughKm = 100,
            firstTierVnd = 150_000, baseVnd = 200_000, extraVndPerKm = 3_000, changeReason = "Concurrency fixture"
        }, ct);
        Task<HttpResponseMessage> Submit() => ae.PostAsJsonAsync(path + "/proposals", new
        {
            expectedRevision = 0, officeCode, destination, quoteId = quote.GetProperty("quoteId").GetGuid(),
            pricingVersion = Version(quote), preparationHours = 1, surveyDurationMinutes = 60,
            proposedAt = DateTimeOffset.UtcNow.AddDays(5), gardenAddress = "Concurrency fixture"
        }, ct);

        await using var gate = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        await gate.OpenAsync(ct);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var payments = db.Set<FarmMonitoring.Domain.Entities.SiteVisitPayment>();
        var orders = db.Set<FarmMonitoring.Domain.Entities.PayOsTransaction>();
        var priorPaymentCount = await payments.CountAsync(ct);
        var priorOrderCount = await orders.CountAsync(ct);
        async Task Sql(string sql, CancellationToken token)
        {
            await using var command = new Npgsql.NpgsqlCommand(sql, gate);
            await command.ExecuteNonQueryAsync(token);
        }

        async Task WaitForBlockedLock(long key, string mode)
        {
            await using var command = new Npgsql.NpgsqlCommand("""
                SELECT EXISTS (
                    SELECT 1 FROM pg_locks
                    WHERE locktype = 'advisory' AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                        AND classid = 0 AND objid::bigint = @key AND objsubid = 1 AND mode = @mode AND NOT granted
                )
                """, gate);
            command.Parameters.AddWithValue("key", key);
            command.Parameters.AddWithValue("mode", mode);
            while (!Equals(true, await command.ExecuteScalarAsync(ct)))
                await Task.Delay(25, ct);
        }

        var table = adminFirst ? "travel_fee_policy_versions" : "site_visit_proposals";
        var failure = failFirst ? "RAISE EXCEPTION 'Transaction rollback fixture';" : "";
        try
        {
            await Sql($"""
                CREATE FUNCTION travel_fee_test_gate() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    PERFORM pg_advisory_xact_lock({gateKey}::bigint);
                    {failure}
                    RETURN NEW;
                END
                $$;
                CREATE TRIGGER travel_fee_test_gate AFTER INSERT ON {table}
                    FOR EACH ROW EXECUTE FUNCTION travel_fee_test_gate();
                """, ct);
            Task<HttpResponseMessage> first;
            Task<HttpResponseMessage> second;
            await Sql($"SELECT pg_advisory_lock({gateKey}::bigint)", ct);
            try
            {
                first = adminFirst ? Publish() : Submit();
                await WaitForBlockedLock(gateKey, "ExclusiveLock");
                second = adminFirst ? Submit() : Publish();
                await WaitForBlockedLock(47102201, adminFirst ? "ShareLock" : "ExclusiveLock");
            }
            finally
            {
                await Sql($"SELECT pg_advisory_unlock({gateKey}::bigint)", CancellationToken.None);
            }

            using var firstResponse = await first.WaitAsync(ct);
            using var secondResponse = await second.WaitAsync(ct);
            using var publication = adminFirst ? firstResponse : secondResponse;
            using var submission = adminFirst ? secondResponse : firstResponse;
            Assert.Equal(adminFirst && failFirst ? HttpStatusCode.InternalServerError : HttpStatusCode.OK, publication.StatusCode);
            var expectedSubmission = (adminFirst, failFirst) switch
            {
                (true, false) => HttpStatusCode.Conflict,
                (false, true) => HttpStatusCode.InternalServerError,
                _ => HttpStatusCode.OK
            };
            Assert.Equal(expectedSubmission, submission.StatusCode);
            if (expectedSubmission == HttpStatusCode.Conflict)
                Assert.Contains("Biểu phí đã thay đổi",
                    (await submission.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("message").GetString());

            var effective = await Data(admin.GetAsync(policies, ct));
            Assert.Equal(version + (publication.IsSuccessStatusCode ? 1 : 0), effective.GetProperty("id").GetInt32());
            Assert.Equal(publication.IsSuccessStatusCode ? 150_000 : 100_000,
                effective.GetProperty("tariff").GetProperty("firstTierVnd").GetInt64());
            Assert.Equal(priorPaymentCount, await payments.CountAsync(ct));
            Assert.Equal(priorOrderCount, await orders.CountAsync(ct));
            await using var remainingLocks = new Npgsql.NpgsqlCommand("""
                SELECT count(*) FROM pg_locks
                WHERE locktype = 'advisory' AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                    AND classid = 0 AND objid IN (47102201, 47102202) AND objsubid = 1
                """, gate);
            Assert.Equal(0L, await remainingLocks.ExecuteScalarAsync(ct));
            var visit = await Data(ae.GetAsync(path, ct));
            var consultationId = int.Parse(path.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);
            var proposals = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>()
                .Where(row => row.ConsultationId == consultationId).ToListAsync(ct);
            if (submission.IsSuccessStatusCode)
            {
                var saved = Assert.Single(proposals);
                Assert.Equal(100_000, saved.AmountVnd);
                Assert.Equal(Version(quote), saved.TariffVersion);
                var snapshot = visit.GetProperty("current").GetProperty("pricingSnapshot");
                Assert.Equal(50_000m, snapshot.GetProperty("appliedDistanceMeters").GetDecimal());
                Assert.Equal(Version(quote), snapshot.GetProperty("tariff").GetProperty("version").GetString());
                Assert.Equal(100_000, snapshot.GetProperty("tariff").GetProperty("firstTierVnd").GetInt64());
            }
            else
            {
                Assert.Empty(proposals);
                Assert.Equal(0, visit.GetProperty("revision").GetInt32());
                Assert.Equal(0, visit.GetProperty("processingVersion").GetInt32());
            }
        }
        finally
        {
            await Sql($"""
                DROP TRIGGER IF EXISTS travel_fee_test_gate ON {table};
                DROP FUNCTION IF EXISTS travel_fee_test_gate();
                """, CancellationToken.None);
            await db.Set<FarmMonitoring.Domain.Entities.TravelFeePolicyVersion>().Where(row => row.Id > version).ExecuteDeleteAsync();
            var fixtureOfficeId = office.GetProperty("id").GetInt32();
            await db.Set<FarmMonitoring.Domain.Entities.SiteVisitOfficeLocation>()
                .Where(row => row.Id == fixtureOfficeId).ExecuteDeleteAsync();
        }
    }

    private sealed class QuoteCacheClock : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    private sealed class IsolatedPayOs : IPayOsClient
    {
        private readonly FarmMonitoring.Infrastructure.PayOsSdkClient verifier = new(
            Microsoft.Extensions.Options.Options.Create(new FarmMonitoring.Infrastructure.PayOsSettings
            {
                ClientId = "test-only", ApiKey = "test-only", ChecksumKey = "test-only"
            }));

        public List<long> Amounts { get; } = [];
        public bool RejectNextLink { get; set; }
        public bool IsConfigured => true;
        public string Status { get; set; } = "Pending";
        public long AmountPaid { get; set; }
        private static string Link(long order) => $"fixture-{order}";
        private static string VietnamTime() => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7))
            .ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

        public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description,
            string publicStatusToken, DateTimeOffset expiresAt, CancellationToken ct)
        {
            Amounts.Add(amountVnd);
            if (RejectNextLink)
            {
                RejectNextLink = false;
                throw new PayOS.Exceptions.ApiException(400, "FIXTURE", "Amount exceeds the test channel limit.",
                    new Dictionary<string, object>());
            }
            return Task.FromResult(new PayOsLinkResult(Link(orderCode), "https://checkout.invalid/test", "fixture", expiresAt));
        }

        public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct) =>
            Task.FromResult(new PayOsProviderStatus(Status, AmountPaid, Link(orderCode), "fixture", VietnamTime()));

        public object Verified(long orderCode, long amount) => new { fixtureCallback = true, orderCode, amount };

        public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct)
        {
            using var json = JsonDocument.Parse(rawJson);
            if (!json.RootElement.TryGetProperty("fixtureCallback", out _))
                return verifier.VerifyWebhookAsync(rawJson, ct);
            var order = json.RootElement.GetProperty("orderCode").GetInt64();
            return Task.FromResult(new PayOsVerifiedWebhook(true, "00", order,
                json.RootElement.GetProperty("amount").GetInt64(), Link(order), "fixture", VietnamTime()));
        }
    }


    private sealed class FixedRoute(decimal distanceMeters = 100100m, decimal durationSeconds = 32400m, decimal? returnDistance = null) : ISiteVisitRoutingClient
    {
        public int Calls { get; private set; }

        public Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct)
        {
            Calls++;
            if (destination.Latitude == 14m)
                throw new FarmMonitoring.Application.Common.BusinessRuleException("OSRM phản hồi quá thời gian.");
            if (destination.Latitude is 12m or 15m || origin.Latitude is 13m or 15m)
                throw new FarmMonitoring.Application.Common.BusinessRuleException("Không tìm được tuyến đường.");
            var returning = returnDistance.HasValue && origin.Latitude == 10.25m;
            return Task.FromResult(new SiteVisitRoute(returning ? returnDistance!.Value : distanceMeters, returning ? 7200m : durationSeconds,
                [[origin.Longitude, origin.Latitude], [destination.Longitude, destination.Latitude]]));
        }
    }

    [Fact]
    public async Task Admin_office_catalog_supports_multiple_offices_and_snapshots_the_selected_location()
    {
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        const string officeUrl = "https://maps.google.com/?q=10.1,105.1";

        await Expect(HttpStatusCode.Forbidden, engineer.PostAsJsonAsync("/api/site-visit-offices", new { name = "Trụ sở", mapsUrl = officeUrl }));
        await Expect(HttpStatusCode.BadRequest, admin.PostAsJsonAsync("/api/site-visit-offices", new { name = "Trụ sở", mapsUrl = "https://example.com" }));
        await Expect(HttpStatusCode.BadRequest, admin.PostAsJsonAsync("/api/site-visit-offices", new { name = "Trụ sở", mapsUrl = "https://www.google.com/maps/@10,105,15z" }));

        var first = await Data(admin.PostAsJsonAsync("/api/site-visit-offices", new { name = "Chi nhánh A", mapsUrl = officeUrl }));
        Assert.Equal(10.1m, first.GetProperty("coordinates").GetProperty("latitude").GetDecimal());
        var second = await Data(admin.PostAsJsonAsync("/api/site-visit-offices", new { name = "Chi nhánh B", mapsUrl = "https://maps.google.com/?q=10.2,105.2" }));
        var third = await Data(admin.PostAsJsonAsync("/api/site-visit-offices", new { name = "Chi nhánh C", mapsUrl = "https://maps.google.com/?q=10.3,105.3" }));
        var offices = (await Data(engineer.GetAsync(path))).GetProperty("offices");
        Assert.Equal(3, offices.GetArrayLength());
        Assert.Equal(new[] { first, second, third }.Select(office => office.GetProperty("id").GetInt32()).Order(),
            offices.EnumerateArray().Select(office => office.GetProperty("id").GetInt32()).Order());
        var officeCode = first.GetProperty("code").GetString();
        var preview = await Data(engineer.PostAsJsonAsync(path + "/fee-preview", new { officeCode, distanceKm = 45 }));
        Assert.Equal(100000, preview.GetProperty("amountVnd").GetInt64());
        var state = await Data(Proposal(engineer, path, 0, 45, Version(preview), officeCode: officeCode));
        var report = state.GetProperty("current");
        Assert.Equal("Chi nhánh A", report.GetProperty("officeLabel").GetString());
        Assert.Equal(officeUrl, report.GetProperty("officeMapsUrl").GetString());
    }

    [Fact]
    public async Task Legacy_threshold_configuration_does_not_change_official_tariff()
    {
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead("ON_SITE"); var path = lead + "/site-visit";
        var oldPreview = await Data(Preview(engineer,path,45));
        async Task CheckTariff(string threshold)
        {
            await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string,string?> { ["SiteVisitPricing:T1Km"] = threshold })));
            using var next = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
            next.DefaultRequestHeaders.Authorization = engineer.DefaultRequestHeaders.Authorization;
            var preview = await Data(Preview(next,path,45));
            Assert.Equal(100000L, preview.GetProperty("amountVnd").GetInt64());
            Assert.Equal(Version(oldPreview), Version(preview));
        }
        await CheckTariff("");
        await CheckTariff("50");
    }

    [Fact]
    public async Task B912_keeps_preferred_channel_and_allows_explicit_changes_both_ways()
    {
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead("ONLINE");
        var id = int.Parse(lead.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Consultations.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Channel, (string?)null).SetProperty(x => x.PreferredChannel, "ONLINE"));
        var visit = await Data(engineer.GetAsync(lead + "/site-visit"));
        Assert.Equal("ONLINE", visit.GetProperty("processingChannel").GetString());
        Assert.Equal(0, visit.GetProperty("processingVersion").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await engineer.GetAsync(lead + "/crop-flex-policy")).StatusCode);
        await Expect(HttpStatusCode.Conflict, engineer.PostAsJsonAsync(lead + "/site-visit/proposals",
            new { channel = "ON_SITE", expectedRevision = 0 }));
        await Data(ChangeChannel(engineer, lead, "ON_SITE", 0, 0));
        await Data(ChangeChannel(engineer, lead, "ONLINE", 0, 1));
        var detail = await Data(engineer.GetAsync(lead));
        Assert.Equal("ONLINE", detail.GetProperty("preferredChannel").GetString());
        Assert.Equal("ONLINE", detail.GetProperty("channel").GetString());
    }

    private static Task<HttpResponseMessage> ChangeChannel(HttpClient engineer, string lead, string channel,
        int revision, int processingVersion = 0, string? reason = null) => engineer.PutAsJsonAsync(lead + "/channel",
        new { channel, expectedRevision = revision, expectedProcessingVersion = processingVersion, reason });

    [Theory]
    [InlineData("PENDING")]
    [InlineData("RETURNED")]
    [InlineData("APPROVED_FREE")]
    [InlineData("APPROVED_FREE_DEPARTED")]
    [InlineData("APPROVED_UNPAID")]
    public async Task B912_withdraws_visit_and_preserves_revision(string phase)
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var km = phase.StartsWith("APPROVED_FREE") ? 5m : 45m;
        var appointment = DateTimeOffset.UtcNow.AddDays(8);
        var quote = await Data(Preview(engineer, path, km));
        await Data(Proposal(engineer, path, 0, km, Version(quote), proposedAt: appointment));
        if (phase == "PENDING")
            await Expect(HttpStatusCode.BadRequest, ChangeChannel(engineer, lead, "ONLINE", 1));
        if (phase == "RETURNED")
            await Data(Review(admin, path, 1, false, "Bổ sung thông tin"));
        if (phase.StartsWith("APPROVED"))
            await Data(Review(admin, path, 1, true));
        if (phase == "APPROVED_FREE_DEPARTED")
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var id = int.Parse(lead.Split('/')[3]);
            await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(p => p.ConsultationId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.WorkStartAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
            await Data(Depart(engineer, path, 1));
            await Expect(HttpStatusCode.Conflict, ChangeChannel(engineer, lead, "ONLINE", 1));
            return;
        }
        var before = (await Data(admin.GetAsync(path))).GetProperty("current");
        var after = await Data(ChangeChannel(engineer, lead, "ONLINE", 1, reason: "Khách đổi sang trực tuyến"));
        var revision = after.GetProperty("current");
        Assert.Equal("ONLINE", after.GetProperty("processingChannel").GetString());
        Assert.Equal("WITHDRAWN", revision.GetProperty("reviewStatus").GetString());
        Assert.Equal(before.GetProperty("reviewedAt").ToString(), revision.GetProperty("reviewedAt").ToString());
        Assert.Equal(before.GetProperty("scheduledAt").ToString(), revision.GetProperty("scheduledAt").ToString());
        await Expect(HttpStatusCode.Conflict, Review(admin, path, 1, true));
        await Expect(HttpStatusCode.Conflict, Depart(engineer, path, 1));
        await Expect(HttpStatusCode.Conflict, ChangeChannel(engineer, lead, "ONLINE", 1));
        if (phase == "APPROVED_FREE")
        {
            var next = await Lead("ON_SITE") + "/site-visit";
            var nextQuote = await Data(Preview(engineer, next, km));
            await Data(Proposal(engineer, next, 0, km, Version(nextQuote), proposedAt: appointment));
        }
    }

    [Theory]
    [InlineData("Pending", "Cancelled", true)]
    [InlineData("Pending", "Paid", false)]
    [InlineData("Paid", "Paid", false)]
    [InlineData("Unknown", "Unknown", false)]
    public async Task B912_switches_only_after_payos_confirms_link_closed_and_unpaid(string providerState, string afterCancel, bool allowed)
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var quote = await Data(Preview(engineer, path, 45m));
        await Data(Proposal(engineer, path, 0, 45m, Version(quote)));
        await Data(Review(admin, path, 1, true));
        var gateway = new WithdrawalPayOs(providerState, afterCancel);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = int.Parse(lead.Split('/')[3]);
        var proposal = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().SingleAsync(x => x.ConsultationId == id);
        db.Set<FarmMonitoring.Domain.Entities.PayOsTransaction>().Add(new()
        {
            ProposalId = proposal.Id, OrderCode = 912000 + id, AmountVnd = proposal.AmountVnd, PaymentLinkId = $"isolated-link-{912000 + id}",
            Status = "PENDING", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), CreatedAt = DateTimeOffset.UtcNow, CreatedBy = proposal.CreatedBy
        });
        await db.SaveChangesAsync();
        using var isolated = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IPayOsClient>(gateway)));
        using var ae = isolated.CreateClient();
        ae.DefaultRequestHeaders.Authorization = engineer.DefaultRequestHeaders.Authorization;
        var first = ChangeChannel(ae, lead, "ONLINE", 1);
        if (allowed)
        {
            var second = ChangeChannel(ae, lead, "ONLINE", 1);
            var results = await Task.WhenAll(first, second);
            try
            {
                Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
                Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
            }
            finally { foreach (var result in results) result.Dispose(); }
        }
        else await Expect(HttpStatusCode.Conflict, first);
        Assert.Equal(providerState == "Pending" ? 1 : 0, gateway.CancelCount);
        var saved = await db.Set<FarmMonitoring.Domain.Entities.PayOsTransaction>().AsNoTracking()
            .SingleAsync(x => x.ProposalId == proposal.Id);
        Assert.Equal(allowed ? "FAILED" : "PENDING", saved.Status);
        var refreshed = await Data(admin.GetAsync(path));
        Assert.Equal(allowed ? "WITHDRAWN" : "APPROVED", refreshed.GetProperty("current").GetProperty("reviewStatus").GetString());
    }

    private sealed class WithdrawalPayOs(string initial, string afterCancel) : IPayOsClient
    {
        public int CancelCount { get; private set; }
        public bool IsConfigured => true;

        public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct)
        {
            var state = CancelCount == 0 ? initial : afterCancel;
            return Task.FromResult(new PayOsProviderStatus(state, state == "Paid" ? 100_000 : 0,
                $"isolated-link-{orderCode}", "", "", orderCode, 100_000));
        }

        public Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
        {
            CancelCount++;
            return Task.CompletedTask;
        }

        public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description, string token,
            DateTimeOffset expiresAt, CancellationToken ct) => throw new NotSupportedException();

        public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(-1440)]
    public async Task Expired_visit_cannot_depart_or_create_history(int offset)
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);
        var id = int.Parse(path.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var current = db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(x => x.ConsultationId == id);
        var appointment = DateTimeOffset.UtcNow.AddMinutes(offset);
        await current.ExecuteUpdateAsync(s => s.SetProperty(x => x.ProposedAt, appointment));
        Assert.False((await Data(engineer.GetAsync(path))).GetProperty("current").GetProperty("canDepart").GetBoolean());
        await Expect(HttpStatusCode.Conflict, Depart(engineer, path, 1));
        Assert.Null((await current.SingleAsync()).DepartedAt);
        Assert.False(await db.Set<FarmMonitoring.Domain.Entities.ConsultationHistory>()
            .AnyAsync(h => h.ConsultationId == id && h.Action == FarmMonitoring.Domain.Entities.ConsultationAction.SITE_VISIT_DEPARTED));
    }

    [Fact]
    public async Task B912_late_before_appointment_is_allowed_and_legacy_survey_requires_arrival_and_start()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);
        var lead = path[..^"/site-visit".Length];
        await Expect(HttpStatusCode.Conflict, ChangeChannel(engineer, lead, "ONLINE", 1));
        await Expect(HttpStatusCode.Conflict, Survey(engineer, lead));
        var id = int.Parse(lead.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(x => x.ConsultationId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProposedAt, DateTimeOffset.UtcNow.AddMinutes(10)));
        var departure = await Data(Depart(engineer, path, 1));
        Assert.True(departure.GetProperty("current").GetProperty("departedLate").GetBoolean());
        await Data(Arrive(engineer, path, 1, [Png]));
        await Expect(HttpStatusCode.Conflict, Survey(engineer, lead));
        await Data(StartSurvey(engineer, path, 1));
        await Expect(HttpStatusCode.Created, Survey(engineer, lead));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ONLINE")]
    public async Task Online_and_legacy_leads_cannot_write_an_on_site_survey(string? channel)
    {
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead(channel);
        await Expect(HttpStatusCode.Conflict, Survey(engineer, lead));
        var detail = await Data(engineer.GetAsync(lead));
        Assert.Equal(channel, detail.GetProperty("channel").GetString());
    }

    [Fact]
    public async Task Unassigned_engineer_cannot_create_on_site_survey()
    {
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead("ON_SITE", assign: false);
        await Expect(HttpStatusCode.Forbidden, Survey(engineer,lead));
        var id = int.Parse(lead.Split('/')[^1]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Consultations.AsNoTracking().Include(c=>c.History).SingleAsync(c=>c.Id==id);
        Assert.Null(row.EngineerId);
        Assert.Equal("NEW",row.Status.ToString());
        Assert.Single(row.History);
        Assert.False(await db.Set<FarmMonitoring.Domain.Entities.FarmSurvey>().AnyAsync(s=>s.ConsultationId==id));
    }

    [Fact]
    public async Task First_channel_switch_to_online_is_effective_without_admin_review()
    {
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead("ON_SITE");
        await Expect(HttpStatusCode.Conflict, engineer.PostAsJsonAsync(lead + "/site-visit/proposals",
            new { expectedRevision = 0, channel = "ONLINE" }));
        var switched = await Data(ChangeChannel(engineer, lead, "ONLINE", 0));
        Assert.Equal("ONLINE", switched.GetProperty("channel").GetString());
        Assert.Equal(JsonValueKind.Null, switched.GetProperty("current").ValueKind);
        await Expect(HttpStatusCode.Conflict, Survey(engineer, lead));
    }

    [Fact]
    public async Task First_on_site_report_requires_effective_on_site_channel_before_approval()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ONLINE");
        var path = lead + "/site-visit";
        await Expect(HttpStatusCode.Conflict, Preview(engineer, path, 45));
        var switched = await Data(ChangeChannel(engineer, lead, "ON_SITE", 0));
        Assert.Equal("ON_SITE", switched.GetProperty("processingChannel").GetString());
        var preview = await Data(Preview(engineer, path, 45));
        const string reason = "Khách xác nhận muốn được tư vấn tại vườn.";
        var pending = await Data(Proposal(engineer, path, 0, 45, Version(preview),
            channel: "ON_SITE", changeReason: reason, processingVersion: 1));
        Assert.Equal("ON_SITE", pending.GetProperty("channel").GetString());
        Assert.Equal("PENDING", pending.GetProperty("current").GetProperty("reviewStatus").GetString());
        Assert.Equal(reason, pending.GetProperty("current").GetProperty("changeReason").GetString());
        await Expect(HttpStatusCode.Conflict, Survey(engineer, lead));
        var approved = await Data(Review(admin, path, 1, true));
        Assert.Equal("UNPAID", approved.GetProperty("current").GetProperty("paymentStatus").GetString());
    }

    [Fact]
    public async Task Approval_of_zero_fee_visit_confirms_schedule_without_payment()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var preview = await Data(Preview(engineer,path, 5m));
        Assert.Equal(0L,preview.GetProperty("amountVnd").GetInt64());
        await Expect(HttpStatusCode.Conflict,Proposal(engineer,path,0,5,"outdated-test-version", staleVersion: true));
        await Data(Proposal(engineer,path,0,5,Version(preview)));
        await Expect(HttpStatusCode.Conflict,Schedule(admin,path,1));
        await Expect(HttpStatusCode.BadRequest, ChangeChannel(engineer, lead, "ONLINE", 1));
        await OneTransition(()=>Review(admin,path,1,true));
        await Expect(HttpStatusCode.Conflict,Schedule(admin,path,1));
        var scheduled = await Data(admin.GetAsync(path));
        var current = scheduled.GetProperty("current");
        Assert.Equal("NOT_REQUIRED",current.GetProperty("paymentStatus").GetString());
        Assert.NotEqual(JsonValueKind.Null, current.GetProperty("scheduledAt").ValueKind);
        Assert.Equal(JsonValueKind.Null,current.GetProperty("payment").ValueKind);
        await Expect(HttpStatusCode.Conflict,Proposal(engineer,path,1,5,Version(preview)));
        await Expect(HttpStatusCode.Conflict,Survey(engineer,lead));
    }

    [Fact]
    public async Task Paid_scheduled_visit_can_depart_before_appointment_and_repeated_request_is_idempotent()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);

        var before = await Data(engineer.GetAsync(path));
        Assert.Equal("WAITING_DEPARTURE", before.GetProperty("current").GetProperty("workStatus").GetString());
        Assert.True(before.GetProperty("current").GetProperty("canDepart").GetBoolean());
        Assert.True(before.GetProperty("schedule").GetProperty("canDepart").GetBoolean());
        Assert.False(before.GetProperty("schedule").GetProperty("canReschedule").GetBoolean());
        var current = before.GetProperty("current");
        Assert.Equal(current.GetProperty("proposedAt").GetDateTimeOffset().AddHours(-1), current.GetProperty("expectedDepartureAt").GetDateTimeOffset());
        var started = await Data(Depart(engineer, path, 1));
        var departedAt = started.GetProperty("current").GetProperty("departedAt").GetDateTimeOffset();
        Assert.Equal("TRAVELING", started.GetProperty("current").GetProperty("workStatus").GetString());
        Assert.True(departedAt <= DateTimeOffset.UtcNow);

        var repeated = await Data(Depart(engineer, path, 1));
        var repeatedAt = repeated.GetProperty("current").GetProperty("departedAt").GetDateTimeOffset();
        Assert.InRange(Math.Abs((repeatedAt - departedAt).TotalMilliseconds), 0, 1);
        var id = int.Parse(path.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Set<FarmMonitoring.Domain.Entities.ConsultationHistory>().CountAsync(x => x.ConsultationId == id && x.Action == FarmMonitoring.Domain.Entities.ConsultationAction.SITE_VISIT_DEPARTED));
    }

    [Fact]
    public async Task Departure_is_allowed_before_work_start_for_a_scheduled_paid_visit()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin, departureTimePassed: false);

        var current = (await Data(engineer.GetAsync(path))).GetProperty("current");
        Assert.Equal("WAITING_DEPARTURE", current.GetProperty("workStatus").GetString());
        Assert.True(current.GetProperty("canDepart").GetBoolean());
        Assert.Equal(JsonValueKind.Null, current.GetProperty("canDepartReason").ValueKind);

        var started = (await Data(Depart(engineer, path, 1))).GetProperty("current");
        Assert.Equal("TRAVELING", started.GetProperty("workStatus").GetString());
        Assert.True(started.GetProperty("departedAt").GetDateTimeOffset() < current.GetProperty("workStartAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Missing_work_start_is_recomputed_from_saved_preparation_and_route_duration()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);
        var id = int.Parse(path.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var proposal = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().SingleAsync(x => x.ConsultationId == id);
        var calculatedStart = proposal.ProposedAt!.Value.AddSeconds(-(double)(proposal.PreparationDurationSeconds!.Value + proposal.DrivingDurationSeconds!.Value));
        proposal.WorkStartAt = null;
        await db.SaveChangesAsync();

        var current = (await Data(engineer.GetAsync(path))).GetProperty("current");
        Assert.Equal(calculatedStart, current.GetProperty("workStartAt").GetDateTimeOffset());
        Assert.True(current.GetProperty("canDepart").GetBoolean());
        await Data(Depart(engineer, path, 1));
    }

    [Fact]
    public async Task Missing_work_start_inputs_do_not_default_to_allowing_departure()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);
        var id = int.Parse(path.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(x => x.ConsultationId == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.WorkStartAt, (DateTimeOffset?)null)
            .SetProperty(x => x.PreparationDurationSeconds, (decimal?)null)
            .SetProperty(x => x.DrivingDurationSeconds, (decimal?)null));

        var current = (await Data(engineer.GetAsync(path))).GetProperty("current");
        Assert.False(current.GetProperty("canDepart").GetBoolean());
        Assert.Contains("Không đủ dữ liệu", current.GetProperty("canDepartReason").GetString());
        await Expect(HttpStatusCode.Conflict, Depart(engineer, path, 1));
    }

    [Fact]
    public async Task Arrival_and_starting_survey_are_separate_idempotent_transitions()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);
        await Data(Depart(engineer, path, 1));
        await Expect(HttpStatusCode.BadRequest, Arrive(engineer, path, 1, []));

        var arrivedState = await Data(Arrive(engineer, path, 1, [Png]));
        var arrived = arrivedState.GetProperty("current");
        Assert.Equal("ARRIVED", arrived.GetProperty("workStatus").GetString());
        var arrivedAt = arrived.GetProperty("arrivedAt").GetDateTimeOffset();
        Assert.Equal(JsonValueKind.Null, arrived.GetProperty("surveyStartedAt").ValueKind);
        Assert.Single(arrived.GetProperty("arrivalImages").EnumerateArray());

        var repeatedArrival = (await Data(Arrive(engineer, path, 1, [Png]))).GetProperty("current");
        Assert.InRange(Math.Abs((arrivedAt - repeatedArrival.GetProperty("arrivedAt").GetDateTimeOffset()).TotalMilliseconds), 0, 1);
        var evidenceUpdate = new
        {
            expectedRevision = 1,
            updateEvidence = true,
            images = new[] { new { contentType = "image/png", dataBase64 = Png }, new { contentType = "image/png", dataBase64 = Png } }
        };
        var edited = (await Data(engineer.PostAsJsonAsync(path + "/arrive", evidenceUpdate))).GetProperty("current");
        Assert.Equal("ARRIVED", edited.GetProperty("workStatus").GetString());
        Assert.InRange(Math.Abs((arrivedAt - edited.GetProperty("arrivedAt").GetDateTimeOffset()).TotalMilliseconds), 0, 0.001);
        Assert.Equal(2, edited.GetProperty("arrivalImages").GetArrayLength());
        var id = int.Parse(path.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Set<FarmMonitoring.Domain.Entities.ConsultationHistory>().CountAsync(x => x.ConsultationId == id && x.Action == FarmMonitoring.Domain.Entities.ConsultationAction.SITE_VISIT_ARRIVED));

        var surveying = (await Data(StartSurvey(engineer, path, 1))).GetProperty("current");
        Assert.Equal("SURVEYING", surveying.GetProperty("workStatus").GetString());
        await Expect(HttpStatusCode.Conflict, engineer.PostAsJsonAsync(path + "/arrive", evidenceUpdate));
        var surveyStartedAt = surveying.GetProperty("surveyStartedAt").GetDateTimeOffset();
        Assert.True(surveyStartedAt >= arrivedAt);
        var repeatedStart = (await Data(StartSurvey(engineer, path, 1))).GetProperty("current");
        Assert.InRange(Math.Abs((surveyStartedAt - repeatedStart.GetProperty("surveyStartedAt").GetDateTimeOffset()).TotalMilliseconds), 0, 1);
        Assert.Equal(1, await db.Set<FarmMonitoring.Domain.Entities.ConsultationHistory>().CountAsync(x => x.ConsultationId == id && x.Action == FarmMonitoring.Domain.Entities.ConsultationAction.SITE_VISIT_SURVEY_STARTED));
    }

    [Fact]
    public async Task Legacy_paid_scheduled_visit_with_null_work_status_is_derived_read_only_then_started()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);
        var id = int.Parse(path.Split('/')[3]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(x => x.ConsultationId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.WorkStatus, (string?)null));

        var legacyState = await Data(engineer.GetAsync(path));
        var legacy = legacyState.GetProperty("current");
        Assert.Equal("WAITING_DEPARTURE", legacy.GetProperty("workStatus").GetString());
        Assert.True(legacy.GetProperty("canDepart").GetBoolean());
        Assert.Null(await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(x => x.ConsultationId == id)
            .Select(x => x.WorkStatus).SingleAsync());

        var started = await Data(Depart(engineer, path, 1));
        Assert.Equal("TRAVELING", started.GetProperty("current").GetProperty("workStatus").GetString());
        Assert.NotEqual(JsonValueKind.Null, started.GetProperty("current").GetProperty("departedAt").ValueKind);
    }

    [Fact]
    public async Task Visit_without_confirmed_schedule_cannot_depart()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        var preview = await Data(Preview(engineer, path, 45m));
        await Data(Proposal(engineer, path, 0, 45m, Version(preview)));
        await Data(Review(admin, path, 1, true));

        var detail = await Data(engineer.GetAsync(path));
        Assert.Null(detail.GetProperty("current").GetProperty("workStatus").GetString());
        Assert.False(detail.GetProperty("current").GetProperty("canDepart").GetBoolean());
        await Expect(HttpStatusCode.Conflict, Depart(engineer, path, 1));
    }

    [Fact]
    public async Task Calculated_quote_return_then_channel_change_preserves_old_quote()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ON_SITE"); var path = lead + "/site-visit";
        var preview = await Data(Preview(engineer,path,165m));
        Assert.Equal("CALCULATED",preview.GetProperty("status").GetString());
        Assert.Equal(395000L,preview.GetProperty("amountVnd").GetInt64());
        await Expect(HttpStatusCode.BadRequest,Proposal(engineer,path,0,165,Version(preview),620000,"Manual override"));
        await Data(Proposal(engineer,path,0,165,Version(preview)));
        await Expect(HttpStatusCode.BadRequest,Review(admin,path,1,false));
        await Data(Review(admin,path,1,false,"Offer remote consultation first"));
        var switched = await Data(ChangeChannel(engineer, lead, "ONLINE", 1));
        Assert.Equal("ONLINE", switched.GetProperty("channel").GetString());
        var original = switched.GetProperty("current");
        Assert.Equal(1, original.GetProperty("revision").GetInt32());
        Assert.Equal(395000L, original.GetProperty("amountVnd").GetInt64());
        Assert.Equal("WITHDRAWN", original.GetProperty("reviewStatus").GetString());
        Assert.Equal("Offer remote consultation first", original.GetProperty("reviewReason").GetString());
        Assert.Equal(165m, original.GetProperty("distanceKm").GetDecimal());
        await Expect(HttpStatusCode.Conflict, Review(admin, path, 1, true));
        await Expect(HttpStatusCode.Conflict, Survey(engineer, lead));
    }

    [Fact]
    public async Task Approved_but_unpaid_quote_can_be_replaced_only_as_new_unapproved_revision()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ON_SITE"); var path = lead + "/site-visit";
        var first = await Data(Preview(engineer,path,45));
        await Data(Proposal(engineer,path,0,45,Version(first)));
        await Data(Review(admin,path,1,true));
        var second = await Data(Preview(engineer,path,100));
        var later = DateTimeOffset.UtcNow.AddDays(7);
        var newRevision = await Data(Proposal(engineer, path, 1, 100, Version(second), proposedAt: later,
            amountVnd: 0)); // Untrusted UI value cannot override computed amount.
        var revised = newRevision.GetProperty("current");
        Assert.Equal(2,revised.GetProperty("revision").GetInt32());
        Assert.Equal(200000L,revised.GetProperty("amountVnd").GetInt64());
        Assert.Equal("PENDING",revised.GetProperty("reviewStatus").GetString());
        var earlier = Assert.Single(newRevision.GetProperty("history").EnumerateArray(),p=>p.GetProperty("revision").GetInt32()==1);
        Assert.Equal("APPROVED",earlier.GetProperty("reviewStatus").GetString());
        Assert.Equal(100000L,earlier.GetProperty("amountVnd").GetInt64());
        Assert.True(earlier.GetProperty("proposedAt").GetDateTimeOffset()<later);
        await Expect(HttpStatusCode.Conflict,Schedule(admin,path,1));
        await Expect(HttpStatusCode.Conflict,Schedule(admin,path,2));
        await Expect(HttpStatusCode.Conflict,Review(admin,path,1,true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Mf01_contact_is_atomic_and_reuses_only_the_original_receipt(bool paid)
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin);
        var id = int.Parse(path.Split('/')[3]);
        var endpoint = $"/api/mf01/schedules/survey/{id}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var visits = db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Where(p => p.ConsultationId == id);
        var original = await visits.Include(x => x.Payment).SingleAsync();
        var proposed = DateTimeOffset.UtcNow.AddDays(3);
        var change = new { expectedRevision = 1, expectedEventId = 0, outcome = "AGREED", appointmentAt = proposed };
        await Expect(HttpStatusCode.Forbidden, admin.PostAsJsonAsync(endpoint + "/confirm", change));
        await Expect(HttpStatusCode.Conflict, engineer.PostAsJsonAsync(endpoint + "/confirm", change));
        if (paid)
        {
            original.Payment!.Source = "MANUAL";
            original.Payment.VerifiedBy = original.ReviewedBy;
        }
        else
        {
            db.Remove(original.Payment!);
            original.AmountVnd = 0;
        }
        await db.SaveChangesAsync();
        await Data(engineer.PostAsJsonAsync(endpoint + "/preview", change));
        Assert.Single(await visits.ToListAsync());
        var results = await Task.WhenAll(engineer.PostAsJsonAsync(endpoint + "/confirm", change),
            engineer.PostAsJsonAsync(endpoint + "/confirm", change));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var journal = db.Set<FarmMonitoring.Domain.Entities.Mf01ScheduleEvent>().Where(e => e.Kind == "survey" && e.ResourceId == id);
        var first = await journal.SingleAsync();
        await Data(engineer.PostAsJsonAsync(endpoint + "/confirm", new { expectedRevision = 2, expectedEventId = first.Id,
            outcome = "AGREED", appointmentAt = proposed.AddHours(1) }));
        var latest = await visits.SingleAsync(p => p.Revision == 3);
        Assert.Equal(original.RouteSnapshotJson, latest.RouteSnapshotJson);
        Assert.Equal(original.AmountVnd, latest.AmountVnd);
        Assert.Equal(paid ? original.Id : (int?)null, latest.InheritedPaymentProposalId);
        Assert.Equal("WAITING_DEPARTURE", latest.WorkStatus);
        Assert.Equal(0, await visits.SelectMany(x => x.PayOsTransactions).CountAsync());
        var token = await journal.MaxAsync(e => e.Id);
        await Expect(HttpStatusCode.OK, engineer.PostAsJsonAsync(endpoint + "/confirm", new { expectedRevision = 3,
            expectedEventId = token, outcome = "DECLINED", note = "Giữ giờ cũ" }));
        Assert.Equal(3, await visits.CountAsync());
        Assert.Equal(3, await journal.CountAsync());
        var board = await Data(admin.GetAsync("/api/mf01/schedules?needsAction=true&pageSize=1"));
        Assert.Equal(1, board.GetProperty("needsActionCount").GetInt32());
        var item = board.GetProperty("items")[0];
        Assert.Equal("WAITING_RESCHEDULE", item.GetProperty("scheduleCondition").GetString());
        Assert.Equal("ADMIN", item.GetProperty("nextActor").GetString());
        Assert.True(item.GetProperty("canReassign").GetBoolean());
        Assert.False(item.GetProperty("canDepart").GetBoolean());
        Assert.Equal(3, (await Data(engineer.GetAsync(endpoint + "/history"))).GetArrayLength());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Mf01_admin_replaces_engineer_before_contact_and_old_session_loses_access(bool affected, bool missedDeparture)
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var path = await ScheduledPaidVisit(engineer, admin, departureTimePassed: affected);
        var lead = path.Replace("/site-visit", "");
        var id = int.Parse(path.Split('/')[3]);
        using var next = await Login(await ConsultationTestAssignment.CreateEngineerAsync(factory, admin));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var visit = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().Include(p => p.Payment)
            .SingleAsync(p => p.ConsultationId == id);
        visit.Payment!.Source = "MANUAL";
        visit.Payment.VerifiedBy = visit.ReviewedBy;
        await db.SaveChangesAsync();
        if (affected)
        {
            if (missedDeparture)
            {
                visit.WorkStartAt = DateTimeOffset.UtcNow.AddHours(-4);
                visit.ProposedAt = visit.WorkStartAt.Value.AddHours(3);
                visit.ExpectedReturnAt = visit.ProposedAt.Value.AddMinutes(visit.SurveyDurationMinutes!.Value)
                    .AddSeconds((double)visit.ReturnDurationSeconds!.Value);
                visit.PaymentDeadlineAt = visit.WorkStartAt;
                visit.Payment.PaidAt = visit.WorkStartAt.Value.AddMinutes(-1);
            }
            visit.AffectedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        // Compare the persisted appointment on both sides of reassignment (PostgreSQL stores microseconds).
        var fixtureAppointment = visit.ProposedAt;
        await db.Entry(visit).ReloadAsync();
        Assert.Equal(fixtureAppointment!.Value.UtcTicks / 10, visit.ProposedAt!.Value.UtcTicks / 10);
        var originalAppointment = visit.ProposedAt;
        var input = new { engineerId = await ConsultationTestAssignment.EngineerIdAsync(next),
            expectedEngineerId = await ConsultationTestAssignment.EngineerIdAsync(engineer),
            expectedScheduleRevision = 1, expectedEventId = 0, replacementReason = "Điều phối trước khi liên hệ",
            replacementPreparationMinutes = affected && !missedDeparture ? 30 : (int?)null };
        if (affected)
        {
            foreach (var client in new[] { admin, engineer })
            {
                var detail = await Data(client.GetAsync($"/api/mf01/schedules/survey/{id}"));
                Assert.Equal("AFFECTED", detail.GetProperty("scheduleCondition").GetString());
                Assert.Equal(client == admin, detail.GetProperty("canReassign").GetBoolean());
                Assert.Equal(client == engineer, detail.GetProperty("canReschedule").GetBoolean());
                Assert.False(detail.GetProperty("canDepart").GetBoolean());
                Assert.Equal("AFFECTED", (await Data(client.GetAsync(path))).GetProperty("schedule").GetProperty("scheduleCondition").GetString());
            }
            await Expect(HttpStatusCode.NotFound, next.GetAsync($"/api/mf01/schedules/survey/{id}"));
            await Expect(HttpStatusCode.Conflict, admin.PostAsJsonAsync(lead + "/assign",
                input with { replacementPreparationMinutes = 120 }));
        }
        using var assignment = await admin.PostAsJsonAsync(lead + "/assign", input);
        Assert.True(assignment.IsSuccessStatusCode, await assignment.Content.ReadAsStringAsync());
        await ConsultationTestAssignment.AcceptAsync(next, lead, assignment);
        if (missedDeparture)
        {
            var detail = await Data(next.GetAsync($"/api/mf01/schedules/survey/{id}"));
            Assert.True(detail.GetProperty("canReschedule").GetBoolean());
            Assert.False(detail.GetProperty("canDepart").GetBoolean());
            Assert.Equal("AFFECTED", detail.GetProperty("scheduleCondition").GetString());
        }
        await Expect(HttpStatusCode.Forbidden, engineer.PostAsJsonAsync($"/api/mf01/schedules/survey/{id}/confirm",
            new { expectedRevision = 1, expectedEventId = 0, outcome = "DECLINED", note = "Phiên cũ" }));
        Assert.Equal(originalAppointment, (await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>().AsNoTracking()
            .SingleAsync(p => p.ConsultationId == id)).ProposedAt);
    }

    [Fact]
    public async Task Mf01_schedule_migration_round_trip_preserves_consultations()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = await db.Consultations.OrderBy(c => c.Id).Select(c => c.Id).ToArrayAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("LinkRentalTermsAndDepositPolicies");
        Assert.DoesNotContain(await db.Database.GetAppliedMigrationsAsync(), x => x.EndsWith("_Mf01ScheduleEvents"));
        await migrator.MigrateAsync();
        Assert.Equal(ids, await db.Consultations.OrderBy(c => c.Id).Select(c => c.Id).ToArrayAsync());
        Assert.Empty(await db.Set<FarmMonitoring.Domain.Entities.Mf01ScheduleEvent>().ToArrayAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Paid_visit_can_be_rescheduled_without_creating_another_receipt(bool returned)
    {
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        var lead = await Lead("ON_SITE");
        var path = lead + "/site-visit";
        await Data(Proposal(engineer, path, 0, 45, ""));
        await Data(Review(admin, path, 1, true));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = int.Parse(lead.Split('/')[^1]);
        var now = DateTimeOffset.UtcNow;
        var original = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitProposal>()
            .SingleAsync(p => p.ConsultationId == id);
        original.DrivingDurationSeconds = 10800;
        original.WorkStartAt = now.AddMinutes(-1);
        original.Payment = new()
        {
            Source = "PAYOS", PaidAmountVnd = original.AmountVnd, PaidAt = now.AddHours(-1),
            VerifiedAt = now.AddHours(-1), Reference = "PAID-RESCHEDULE"
        };
        await db.SaveChangesAsync();

        await Data(admin.PostAsJsonAsync(path + "/review", new { expectedRevision = 1, decision = "REQUEST_RESCHEDULE" }));
        using var routed = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["SiteVisitLeadTime:Enabled"] = "true" })));
        using var routedEngineer = routed.CreateClient();
        routedEngineer.DefaultRequestHeaders.Authorization = engineer.DefaultRequestHeaders.Authorization;
        var proposedAt = now.AddDays(3);
        var next = (await Data(routedEngineer.PostAsJsonAsync(path + "/proposals", new
        {
            expectedRevision = 1, proposedAt, preparationHours = 2.5m, surveyDurationMinutes = 60
        }))).GetProperty("current");
        Assert.Equal("CONFIRMED", next.GetProperty("paymentStatus").GetString());
        Assert.Equal("PAID-RESCHEDULE", next.GetProperty("payment").GetProperty("reference").GetString());
        Assert.Equal(proposedAt.AddHours(-5.5), next.GetProperty("paymentDeadlineAt").GetDateTimeOffset());
        var revision = 2;
        if (returned)
        {
            await Data(Review(admin, path, 2, false, "Đổi giờ"));
            var retry = await Data(routedEngineer.PostAsJsonAsync(path + "/proposals", new
            {
                expectedRevision = 2, proposedAt = proposedAt.AddHours(1), preparationHours = 2.5m, surveyDurationMinutes = 60
            }));
            Assert.Equal("PAID-RESCHEDULE", retry.GetProperty("current").GetProperty("payment").GetProperty("reference").GetString());
            revision++;
        }
        var reviewed = (await Data(Review(admin, path, revision, true))).GetProperty("current");
        Assert.Equal("WAITING_DEPARTURE", reviewed.GetProperty("workStatus").GetString());
        Assert.NotNull(reviewed.GetProperty("scheduledAt").GetString());
        await Expect(HttpStatusCode.Conflict, Schedule(admin, path, revision));
        Assert.Equal(1, await db.Set<FarmMonitoring.Domain.Entities.SiteVisitPayment>().CountAsync(p => p.Reference == "PAID-RESCHEDULE"));
    }

    [Fact]
    public async Task Concurrent_confirm_and_schedule_record_one_payment_and_restrict_bill_access()
    {
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var lead = await Lead("ON_SITE"); var path = lead + "/site-visit";
        var outsiderEmail = $"outside-{Guid.NewGuid():N}@example.com";
        await Data(factory.CreateFixtureUserAsync(admin,new {email=outsiderEmail,fullName="Other engineer", password="Test-password-123!",roles=new[]{"FarmEngineer"}}));
        using var outsider = await Login(outsiderEmail);
        await Expect(HttpStatusCode.Forbidden, outsider.GetAsync(path));
        await Expect(HttpStatusCode.Forbidden, Proposal(outsider,path,0,45,"unused"));
        var preview = await Data(Preview(engineer,path,45));
        Assert.Equal(100000L, preview.GetProperty("amountVnd").GetInt64());
        await Data(Proposal(engineer,path,0,45,Version(preview)));
        await Expect(HttpStatusCode.Forbidden, Review(engineer,path,1,true));
        await Data(Review(admin,path,1,true));
        await Expect(HttpStatusCode.Conflict,Schedule(admin,path,1));
        var paidAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        object Bill(long amount, string png=Png) => new { expectedRevision=1,paidAmountVnd=amount,paidAt,reference="BANK-"+lead.Split('/')[^1],
            bills=new[] {new {contentType="image/png", dataBase64=png}} };
        var confirm = path+"/payments/confirm";
        await Expect(HttpStatusCode.Forbidden,engineer.PostAsJsonAsync(confirm,Bill(100000)));
        await Expect(HttpStatusCode.UnprocessableEntity,admin.PostAsJsonAsync(confirm,Bill(99999)));
        await Expect(HttpStatusCode.BadRequest,admin.PostAsJsonAsync(confirm,Bill(100000,"AAAA")));
        await Expect(HttpStatusCode.Conflict,Schedule(admin,path,1));
        await OneTransition(()=>admin.PostAsJsonAsync(confirm,Bill(100000)));
        var verified = (await Data(admin.GetAsync(path))).GetProperty("current");
        Assert.Equal("CONFIRMED",verified.GetProperty("paymentStatus").GetString());
        var payment = verified.GetProperty("payment");
        Assert.Equal(100000L,payment.GetProperty("paidAmountVnd").GetInt64());
        Assert.Equal("BANK-"+lead.Split('/')[^1],payment.GetProperty("reference").GetString());
        var adminId = (await Data(admin.GetAsync("/api/auth/me"))).GetProperty("id").GetInt32();
        Assert.Equal(adminId,payment.GetProperty("verifiedBy").GetInt32());
        Assert.True(payment.GetProperty("verifiedAt").GetDateTimeOffset() >= paidAt);
        Assert.Equal(Png,Assert.Single(payment.GetProperty("bills").EnumerateArray()).GetProperty("dataBase64").GetString());
        var engineerPayment = (await Data(engineer.GetAsync(path))).GetProperty("current").GetProperty("payment");
        Assert.True(!engineerPayment.TryGetProperty("bills",out var bills) || bills.ValueKind==JsonValueKind.Null);
        Assert.Equal(100_000, engineerPayment.GetProperty("paidAmountVnd").GetInt64());
        using var owner = await Login("owner@example.com");
        using var guest = factory.CreateApiClient();
        await Expect(HttpStatusCode.Forbidden, owner.GetAsync(path));
        await Expect(HttpStatusCode.Unauthorized, guest.GetAsync(path));
        var technicianEmail = $"receipt-technician-{Guid.NewGuid():N}@example.com";
        await Data(factory.CreateFixtureUserAsync(admin, new
        {
            email = technicianEmail, fullName = "Receipt fixture", password = "Test-password-123!", roles = new[] { "Technician" }
        }));
        using var technician = await Login(technicianEmail);
        await Expect(HttpStatusCode.Forbidden, technician.GetAsync(path));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ownerId = await ConsultationTestAssignment.EngineerIdAsync(owner);
        var leadId = int.Parse(lead.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
        var farm = new FarmMonitoring.Domain.Entities.Farm { Name = "Receipt fixture", CreatedAt = DateTimeOffset.UtcNow };
        farm.UserFarms.Add(new() { UserId = ownerId, CreatedAt = DateTimeOffset.UtcNow });
        db.Add(farm);
        await db.SaveChangesAsync();
        await db.Consultations.Where(row => row.Id == leadId).ExecuteUpdateAsync(set => set
            .SetProperty(row => row.OwnerId, ownerId).SetProperty(row => row.FarmId, farm.Id));
        await Expect(HttpStatusCode.Forbidden, owner.GetAsync(path));
        await Expect(HttpStatusCode.Forbidden, owner.PostAsJsonAsync(path + "/fee-preview", new
        {
            officeCode = Office, destination = new SiteVisitCoordinates(10.25m, 106.75m),
            adjustment = new { distanceKm = 50, source = "CUSTOMER", reason = "Owner fixture" }
        }));
        await Expect(HttpStatusCode.Forbidden, owner.PostAsJsonAsync(path + "/review",
            new { expectedRevision = 1, decision = "REQUEST_RESCHEDULE" }));
        var receipt = await db.Set<FarmMonitoring.Domain.Entities.SiteVisitPayment>().AsNoTracking()
            .SingleAsync(row => row.Reference == "BANK-" + leadId);
        Assert.Equal(100_000, receipt.PaidAmountVnd);
        await Expect(HttpStatusCode.Forbidden,outsider.GetAsync(path));
        await Expect(HttpStatusCode.Conflict,Proposal(engineer,path,1,45,Version(preview)));
        await Expect(HttpStatusCode.Conflict,Survey(engineer,lead));
        await OneTransition(()=>Schedule(admin,path,1));
        await Expect(HttpStatusCode.Conflict,Survey(engineer,lead));
    }
}

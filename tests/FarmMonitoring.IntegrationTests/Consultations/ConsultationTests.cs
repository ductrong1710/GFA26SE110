using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class ConsultationTests : IAsyncLifetime
{
    private readonly ApiFactory factory = new();

    public Task InitializeAsync() => factory.InitializeAsync();
    public Task DisposeAsync() => factory.DisposeAsync().AsTask();

    private const string EvidencePng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        response.EnsureSuccessStatusCode();
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("accessToken").GetString());
        return client;
    }

    [Fact]
    public async Task New_garden_consultation_uses_the_authenticated_owner_without_creating_a_farm()
    {
        using var visitor = factory.CreateApiClient();
        using var owner = await Login("owner@example.com");
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        const string path = "/api/consultations/my/new-garden";
        const string contactPath = path + "/contact";
        async Task<JsonElement> Contact(HttpClient client) =>
            (await client.GetFromJsonAsync<JsonElement>(contactPath)).GetProperty("data");
        var body = new { farmLocation = "New garden", farmArea = 2m, cropType = "Coffee", serviceNeed = "Advice",
            content = "New site", preferredChannel = "ON_SITE", ownerId = -99, phone = "+84901234567" };
        // A public lead with the same contact identity is not linked to the account.
        Assert.Equal(HttpStatusCode.Created, (await visitor.PostAsJsonAsync("/api/consultations", new
        {
            customerName = "Test Account", email = "owner@example.com", phone = "+84909999999",
            body.farmLocation, body.farmArea, body.cropType, body.serviceNeed, body.content, body.preferredChannel
        })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Contact(owner)).GetProperty("phone").ValueKind);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync(contactPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync(contactPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, body with { farmArea = 0m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, body with { phone = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, body with { phone = "123456" })).StatusCode);
        var response = await owner.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        var own = await owner.GetFromJsonAsync<JsonElement>($"/api/consultations/my/{id}");
        Assert.Equal("New garden", own.GetProperty("data").GetProperty("farmLocation").GetString());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/consultations/my")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/consultations/my/2147483647")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync($"/api/consultations/my/{id}")).StatusCode);
        const string otherEmail = "other-garden-owner@example.com";
        (await factory.CreateFixtureUserAsync(admin, new { email = otherEmail, fullName = "Other garden owner",
            password = "Test-password-123!", roles = new[] { "FarmOwner" } })).EnsureSuccessStatusCode();
        using var otherOwner = await Login(otherEmail);
        Assert.Equal(JsonValueKind.Null, (await Contact(otherOwner)).GetProperty("phone").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync($"/api/consultations/my/{id}")).StatusCode);
        var otherList = await otherOwner.GetFromJsonAsync<JsonElement>("/api/consultations/my");
        Assert.Equal(0, otherList.GetProperty("data").GetArrayLength());
        var detail = (await admin.GetFromJsonAsync<JsonElement>($"/api/consultations/{id}")).GetProperty("data");
        Assert.True(detail.GetProperty("ownerId").GetInt32() > 0);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("farmId").ValueKind);
        Assert.Equal("owner@example.com", detail.GetProperty("email").GetString());
        Assert.Equal(body.phone, detail.GetProperty("phone").GetString());
        Assert.Equal("NEW", detail.GetProperty("status").GetString());
        Assert.Contains(detail.GetProperty("history").EnumerateArray(), x => x.GetProperty("action").GetString() == "SUBMITTED");
        Assert.Equal(body.phone, (await Contact(owner)).GetProperty("phone").GetString());
        var edited = body with { phone = "+84907654321" };
        var next = await owner.PostAsJsonAsync(path, edited);
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        var nextId = (await next.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        Assert.Equal(edited.phone, (await Contact(owner)).GetProperty("phone").GetString());
        Assert.Equal(body.phone, (await admin.GetFromJsonAsync<JsonElement>($"/api/consultations/{id}"))
            .GetProperty("data").GetProperty("phone").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        async Task CheckOwnerStatus(string expected)
        {
            var item = await owner.GetFromJsonAsync<JsonElement>($"/api/consultations/my/{id}");
            Assert.Equal(expected, item.GetProperty("data").GetProperty("status").GetString());
            var list = await owner.GetFromJsonAsync<JsonElement>("/api/consultations/my");
            var match = list.GetProperty("data").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id);
            Assert.Equal(expected, match.GetProperty("status").GetString());
        }
        await CheckOwnerStatus("NEW");
        var engineerId = await ConsultationTestAssignment.EngineerIdAsync(engineer);
        await db.Consultations.Where(x => x.Id == id).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Status, ConsultationStatus.IN_PROGRESS).SetProperty(x => x.EngineerId, engineerId));
        await CheckOwnerStatus("IN_PROGRESS");
        db.Add(new OnlineConsultationReport { ConsultationId = id, EngineerId = engineerId, Revision = 1,
            Version = 1, Status = OnlineReportStatus.Approved, ContentJson = "{}", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await CheckOwnerStatus("COMPLETED");
        await db.Consultations.Where(x => x.Id == nextId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Phone, "legacy"));
        Assert.Equal(body.phone, (await Contact(owner)).GetProperty("phone").GetString());
    }

    [Fact]
    public async Task Visitor_submission_is_private_and_assigned_engineer_records_follow_up_history()
    {
        using var visitor = factory.CreateApiClient();
        var submitted = await visitor.PostAsJsonAsync("/api/consultations", new
        {
            customerName = "Consultation customer", cropType = "Coffee", preferredChannel = "ONLINE", phone = "+84901234567", email = "customer@example.com",
            farmLocation = "Can Tho", farmArea = 1.5m, serviceNeed = "Sensor rental", content = "Monitor soil moisture"
        });
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        var receipt = (await submitted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var id = receipt.GetProperty("id").GetInt32();
        Assert.Equal("NEW", receipt.GetProperty("status").GetString());
        Assert.False(receipt.TryGetProperty("phone", out _));
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"/api/consultations/{id}")).StatusCode);
        using var owner = await Login("owner@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/consultations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync($"/api/consultations/{id}/assign", new { })).StatusCode);
        using var engineer = await Login("engineer@example.com");
        using var admin = await Login("admin@example.com");
        var notifications = await admin.GetFromJsonAsync<JsonElement>("/api/notifications?pageSize=100");
        Assert.Contains(notifications.GetProperty("data").EnumerateArray(), x =>
            x.GetProperty("message").GetString()!.Contains($"Yêu cầu tư vấn #{id} "));
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync($"/api/consultations/{id}")).StatusCode);
        var beforeAssignment = await engineer.GetFromJsonAsync<JsonElement>("/api/consultations?pageSize=100");
        Assert.DoesNotContain(beforeAssignment.GetProperty("data").EnumerateArray(), x => x.GetProperty("id").GetInt32() == id);
        var inbox = await admin.GetFromJsonAsync<JsonElement>("/api/consultations?inbox=true&pageSize=100");
        var item = inbox.GetProperty("data").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id);
        Assert.False(item.TryGetProperty("phone", out _));
        using var assigningAdmin = await Login("admin@example.com");
        await ConsultationTestAssignment.AssignAsync(assigningAdmin, engineer, $"/api/consultations/{id}");
        var assigned = await engineer.GetFromJsonAsync<JsonElement>("/api/consultations?pageSize=100");
        var summary = assigned.GetProperty("data").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id);
        Assert.Equal("Consultation customer", summary.GetProperty("customerName").GetString());
        Assert.False(summary.TryGetProperty("phone", out _));
        Assert.False(summary.TryGetProperty("email", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync($"/api/consultations/{id}/assign", new { engineerId = 1 })).StatusCode);
        (await engineer.PostAsJsonAsync($"/api/consultations/{id}/follow-ups", new
        { notes = "Called customer", contactResult = "Customer answered", nextAction = "Arrange survey" })).EnsureSuccessStatusCode();
        var detail = (await engineer.GetFromJsonAsync<JsonElement>($"/api/consultations/{id}")).GetProperty("data");
        Assert.Equal("IN_PROGRESS", detail.GetProperty("status").GetString());
        Assert.Equal("+84901234567", detail.GetProperty("phone").GetString());
        Assert.Equal(2, detail.GetProperty("history").GetArrayLength());
        Assert.Equal("Arrange survey", detail.GetProperty("history")[1].GetProperty("nextAction").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PostAsJsonAsync($"/api/consultations/{id}/follow-ups",
            new { notes = "", contactResult = "", nextAction = "" })).StatusCode);
    }

    [Fact]
    public async Task Assignment_limit_is_atomic_and_approved_return_excludes_only_that_case()
    {
        using var admin = await Login("admin@example.com");
        using var visitor = factory.CreateApiClient();
        var email = $"capacity-{Guid.NewGuid():N}@example.com";
        using var created = await factory.CreateFixtureUserAsync(admin,
            new { email, fullName = "Capacity engineer", password = "Test-password-123!", roles = new[] { "FarmEngineer" } });
        created.EnsureSuccessStatusCode();
        using var engineer = await Login(email);
        var engineerId = await ConsultationTestAssignment.EngineerIdAsync(engineer);

        async Task<string> Submit()
        {
            using var submitted = await visitor.PostAsJsonAsync("/api/consultations", new
            {
                customerName = "Customer", phone = "0901234567", email = "customer@example.com",
                farmLocation = "Can Tho", farmArea = 4, cropType = "Coffee", preferredChannel = "ONLINE",
                serviceNeed = "Monitoring", content = "Request"
            });
            submitted.EnsureSuccessStatusCode();
            var data = (await submitted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            return $"/api/consultations/{data.GetProperty("id").GetInt32()}";
        }

        async Task<JsonElement> Candidate(string lead) =>
            (await admin.GetFromJsonAsync<JsonElement>(lead + "/assignment-candidates")).GetProperty("data")
                .EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == engineerId);

        var first = await Submit();
        await ConsultationTestAssignment.AssignAsync(admin, engineer, first);
        for (var index = 0; index < 8; index++)
            await ConsultationTestAssignment.AssignAsync(admin, engineer, await Submit());
        var next = await Submit();
        var last = await Submit();
        var results = await Task.WhenAll(admin.PostAsJsonAsync(next + "/assign", new { engineerId }),
            admin.PostAsJsonAsync(last + "/assign", new { engineerId }));
        Assert.Single(results, response => response.IsSuccessStatusCode);
        var atCapacity = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        var capacityError = await atCapacity.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Đã đạt giới hạn công việc", capacityError.GetProperty("message").GetString());
        var unassigned = results[0].IsSuccessStatusCode ? last : next;
        Assert.Equal(10, (await Candidate(unassigned)).GetProperty("openCount").GetInt32());

        const string reason = "Bận đột xuất";
        using var requested = await engineer.PostAsJsonAsync(first + "/return-requests", new { reason });
        requested.EnsureSuccessStatusCode();
        var history = (await requested.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("history");
        var requestId = history.EnumerateArray().Last().GetProperty("id").GetInt32();
        Assert.Equal(10, (await Candidate(unassigned)).GetProperty("openCount").GetInt32());
        using var reviewed = await admin.PostAsJsonAsync(first + "/return-requests/review", new { requestId, approve = true });
        reviewed.EnsureSuccessStatusCode();
        var returnedCandidate = await Candidate(first);
        Assert.Equal(9, returnedCandidate.GetProperty("openCount").GetInt32());
        Assert.Equal(reason, returnedCandidate.GetProperty("blockedReason").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(first + "/assign", new { engineerId })).StatusCode);
        await ConsultationTestAssignment.AssignAsync(admin, engineer, unassigned);
        using var closed = await engineer.PostAsJsonAsync(unassigned + "/close", new { status = "COMPLETED" });
        Assert.Equal(HttpStatusCode.NotFound, closed.StatusCode);
        using var invalidCancellation = await engineer.PostAsJsonAsync(unassigned + "/return-requests", new { cancelConsultation = true, reason = " " });
        Assert.Equal(HttpStatusCode.BadRequest, invalidCancellation.StatusCode);
        using var cancellation = await engineer.PostAsJsonAsync(unassigned + "/return-requests", new { cancelConsultation = true, reason = "Khách hàng không còn nhu cầu" });
        cancellation.EnsureSuccessStatusCode();
        var cancellationData = (await cancellation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal("IN_PROGRESS", cancellationData.GetProperty("status").GetString());
        Assert.False(cancellationData.GetProperty("canRequestReturn").GetBoolean());
        var cancelEvent = cancellationData.GetProperty("history").EnumerateArray().Last();
        Assert.Equal("CANCEL_REQUESTED", cancelEvent.GetProperty("action").GetString());
        var cancelDecision = new { requestId = cancelEvent.GetProperty("id").GetInt32(), approve = true };
        using var engineerReview = await engineer.PostAsJsonAsync(unassigned + "/return-requests/review", cancelDecision);
        Assert.Equal(HttpStatusCode.Forbidden, engineerReview.StatusCode);
        using var adminReview = await admin.PostAsJsonAsync(unassigned + "/return-requests/review", cancelDecision);
        adminReview.EnsureSuccessStatusCode();
        Assert.Equal("CANCELLED", (await adminReview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("status").GetString());
        Assert.Equal(9, (await Candidate(first)).GetProperty("openCount").GetInt32());
    }

    [Fact]
    public async Task Concurrent_assignments_have_one_winner_and_other_engineer_cannot_read_or_write()
    {
        using var admin = await Login("admin@example.com");
        var email = $"consultant-{Guid.NewGuid():N}@example.com";
        (await factory.CreateFixtureUserAsync(admin, new { email, fullName = "Second engineer", password = "Test-password-123!", roles = new[] { "FarmEngineer" } })).EnsureSuccessStatusCode();
        using var first = await Login("engineer@example.com");
        using var second = await Login(email);
        using var visitor = factory.CreateApiClient();
        var response = await visitor.PostAsJsonAsync("/api/consultations", new
        { customerName = "Concurrent claim", cropType = "Coffee", preferredChannel = "ONLINE", email = "customer@example.com", farmArea = 4,  phone = "0901234567", farmLocation = "Farm", serviceNeed = "Monitoring", content = "Consultation" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        var firstId = await ConsultationTestAssignment.EngineerIdAsync(first);
        var secondId = await ConsultationTestAssignment.EngineerIdAsync(second);
        var claims = await Task.WhenAll(admin.PostAsJsonAsync($"/api/consultations/{id}/assign", new { engineerId = firstId }),
            admin.PostAsJsonAsync($"/api/consultations/{id}/assign", new { engineerId = secondId }));
        Assert.Single(claims, x => x.StatusCode == HttpStatusCode.OK);
        var conflictingClaim = Assert.Single(claims, x => x.StatusCode == HttpStatusCode.Conflict);
        var conflict = await conflictingClaim.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Phân công đã thay đổi hoặc hồ sơ đã đóng. Vui lòng tải lại hồ sơ.", conflict.GetProperty("message").GetString());
        var loser = claims[0].IsSuccessStatusCode ? second : first;
        Assert.Equal(HttpStatusCode.Forbidden, (await loser.GetAsync($"/api/consultations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await loser.PostAsJsonAsync($"/api/consultations/{id}/follow-ups",
            new { notes = "Unauthorized", contactResult = "Contacted", nextAction = "Survey" })).StatusCode);

        var winner = claims[0].IsSuccessStatusCode ? first : second;
        var winnerId = await ConsultationTestAssignment.EngineerIdAsync(winner);
        var loserId = await ConsultationTestAssignment.EngineerIdAsync(loser);
        var path = $"/api/consultations/{id}";
        await ConsultationTestAssignment.AcceptAsync(winner, path, claims.Single(x => x.IsSuccessStatusCode));
        using var changed = await admin.PostAsJsonAsync(path + "/assign", new { engineerId = loserId, expectedEngineerId = winnerId });
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
        var detail = (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(loserId, detail.GetProperty("engineerId").GetInt32());
        var history = detail.GetProperty("history").EnumerateArray().ToArray();
        var assigned = history.Single(x => x.GetProperty("action").GetString() == "ASSIGNED");
        var reassigned = history.Last();
        Assert.Equal("REASSIGNED", reassigned.GetProperty("action").GetString());
        Assert.False(string.IsNullOrWhiteSpace(reassigned.GetProperty("actorName").GetString()));
        Assert.Equal(assigned.GetProperty("assignedEngineerName").GetString(), reassigned.GetProperty("previousEngineerName").GetString());
        Assert.Equal(detail.GetProperty("engineerName").GetString(), reassigned.GetProperty("assignedEngineerName").GetString());
        Assert.Equal("Second engineer", reassigned.GetProperty(loserId == secondId ? "assignedEngineerName" : "previousEngineerName").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await winner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await loser.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/assign",
            new { engineerId = winnerId, expectedEngineerId = winnerId })).StatusCode);
    }

    [Fact]
    public async Task Pending_replacement_and_rejection_are_distinct_and_manual_assignment_preserves_candidate_order()
    {
        using var admin = await Login("admin@example.com");
        using var first = await Login(await ConsultationTestAssignment.CreateEngineerAsync(factory, admin));
        using var second = await Login(await ConsultationTestAssignment.CreateEngineerAsync(factory, admin));
        using var visitor = factory.CreateApiClient();
        var firstId = await ConsultationTestAssignment.EngineerIdAsync(first);
        var secondId = await ConsultationTestAssignment.EngineerIdAsync(second);

        async Task<string> Submit()
        {
            using var response = await visitor.PostAsJsonAsync("/api/consultations", new
            {
                customerName = "Assignment test", phone = "0901234567", email = "customer@example.com", farmLocation = "Can Tho", farmArea = 4,
                cropType = "Coffee", preferredChannel = "ONLINE", serviceNeed = "Monitoring", content = "Request"
            });
            response.EnsureSuccessStatusCode();
            var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
            return $"/api/consultations/{id}";
        }

        async Task<int> Attempt(HttpResponseMessage response)
        {
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data")
                .GetProperty("assignment").GetProperty("id").GetInt32();
        }

        var path = await Submit();
        using var assigned = await admin.PostAsJsonAsync(path + "/assign", new { engineerId = firstId });
        var original = await Attempt(assigned);
        var replacement = new { engineerId = secondId, expectedEngineerId = firstId, expectedAssignmentId = original };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(path + "/assign", replacement)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/assign", new
        {
            engineerId = firstId, replacement.expectedEngineerId, replacement.expectedAssignmentId, replacementReason = "Schedule"
        })).StatusCode);
        using var replaced = await admin.PostAsJsonAsync(path + "/assign", new
        {
            replacement.engineerId, replacement.expectedEngineerId, replacement.expectedAssignmentId, replacementReason = "Schedule"
        });
        var current = await Attempt(replaced);
        Assert.NotEqual(original, current);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.PostAsJsonAsync(path + "/assignment-response",
            new { assignmentId = original, accept = true })).StatusCode);
        (await second.PostAsJsonAsync(path + "/assignment-response",
            new { assignmentId = current, accept = false, reason = "Unavailable this week" })).EnsureSuccessStatusCode();

        var candidates = (await admin.GetFromJsonAsync<JsonElement>(path + "/assignment-candidates"))
            .GetProperty("data").EnumerateArray().ToArray();
        var adminId = await ConsultationTestAssignment.EngineerIdAsync(admin);
        Assert.DoesNotContain(candidates, x => x.GetProperty("id").GetInt32() == adminId);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Contains(await db.Notifications.AsNoTracking().Where(x => x.UserId == firstId &&
                x.Channel == NotificationChannel.EMAIL && x.EmailAttempts == 0).ToListAsync(), x =>
                x.Subject == "Lượt phân công tư vấn đã được hủy" && x.Message.Contains("Schedule"));
            Assert.Contains(await db.Notifications.AsNoTracking().Where(x => x.UserId == secondId &&
                x.Channel == NotificationChannel.EMAIL && x.EmailAttempts == 0).ToListAsync(), x =>
                x.Subject == "Yêu cầu tư vấn được phân công" && x.Message.Contains("/app/consultations/"));
        }
        var counts = candidates.Select(x => x.GetProperty("openCount").GetInt32()).ToArray();
        Assert.Equal(counts.Order(), counts);
        var candidateIds = candidates.Select(x => x.GetProperty("id").GetInt32()).ToArray();
        // Both test engineers have the same name and zero open cases after replacement and rejection.
        Assert.True(Array.IndexOf(candidateIds, firstId) < Array.IndexOf(candidateIds, secondId));
        var rejected = candidates.Single(x => x.GetProperty("id").GetInt32() == secondId);
        Assert.Equal("Unavailable this week", rejected.GetProperty("rejectionReason").GetString());
        Assert.False(rejected.GetProperty("canAssign").GetBoolean());
        Assert.True(candidates.Single(x => x.GetProperty("id").GetInt32() == firstId).GetProperty("canAssign").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/assign", new { engineerId = secondId })).StatusCode);

        var competing = await Task.WhenAll(Enumerable.Range(0, 2)
            .Select(_ => admin.PostAsJsonAsync(path + "/assign", new { engineerId = firstId })));
        var winner = Assert.Single(competing, response => response.IsSuccessStatusCode);
        Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Conflict);
        var detail = (await winner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(firstId, detail.GetProperty("engineerId").GetInt32());
        Assert.Single(detail.GetProperty("history").EnumerateArray(), item =>
            item.GetProperty("action").GetString() == "ASSIGNMENT_REPLACED" && item.GetProperty("notes").GetString() == "Schedule");
        using var different = await admin.PostAsJsonAsync((await Submit()) + "/assign", new { engineerId = secondId });
        await Attempt(different);

        foreach (var accept in new[] { true, false })
        {
            var race = await Submit();
            using var pending = await admin.PostAsJsonAsync(race + "/assign", new { engineerId = firstId });
            var assignmentId = await Attempt(pending);
            var response = first.PostAsJsonAsync(race + "/assignment-response",
                new { assignmentId, accept, reason = accept ? null : "Cannot attend" });
            var change = admin.PostAsJsonAsync(race + "/assign", new
            {
                engineerId = secondId, expectedEngineerId = firstId, expectedAssignmentId = assignmentId, replacementReason = "Schedule conflict"
            });
            await Task.WhenAll(response, change);
            using var responseResult = await response;
            using var changeResult = await change;
            Assert.NotEqual(responseResult.IsSuccessStatusCode, changeResult.IsSuccessStatusCode);
            if (responseResult.IsSuccessStatusCode)
                Assert.Equal(HttpStatusCode.Conflict, changeResult.StatusCode);
            else
                Assert.Equal(HttpStatusCode.Forbidden, responseResult.StatusCode);
        }

        var noCandidates = await Submit();
        await using var adminScope = factory.Services.CreateAsyncScope();
        var testDb = adminScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var activeEngineers = await testDb.Users.Where(x => x.IsActive &&
            x.UserRoles.Any(role => role.Role.Name == "FarmEngineer")).Select(x => x.Id).ToArrayAsync();
        var engineerAccounts = testDb.Users.Where(x => activeEngineers.Contains(x.Id));
        await engineerAccounts.ExecuteUpdateAsync(update => update.SetProperty(x => x.IsActive, false));
        try
        {
            var empty = (await admin.GetFromJsonAsync<JsonElement>(noCandidates + "/assignment-candidates")).GetProperty("data");
            Assert.Empty(empty.EnumerateArray());
            using var unavailable = await admin.PostAsJsonAsync(noCandidates + "/assign", new { engineerId = firstId });
            Assert.False(unavailable.IsSuccessStatusCode);
            var unchanged = (await admin.GetFromJsonAsync<JsonElement>(noCandidates)).GetProperty("data");
            Assert.Equal("NEW", unchanged.GetProperty("status").GetString());
        }
        finally
        {
            await engineerAccounts.ExecuteUpdateAsync(update => update.SetProperty(x => x.IsActive, true));
        }
    }

    [Fact]
    public async Task Assignment_expires_once_while_engineer_responds_and_can_be_assigned_again()
    {
        using var admin = await Login("admin@example.com");
        using var first = await Login(await ConsultationTestAssignment.CreateEngineerAsync(factory, admin));
        using var second = await Login(await ConsultationTestAssignment.CreateEngineerAsync(factory, admin));
        using var visitor = factory.CreateApiClient();
        using var submitted = await visitor.PostAsJsonAsync("/api/consultations", new
        {
            customerName = "Assignment deadline", cropType = "Coffee", preferredChannel = "ONLINE",
            phone = "0901234567", email = "customer@example.com", farmLocation = "Farm",
            farmArea = 4, serviceNeed = "Monitoring", content = "Consultation"
        });
        submitted.EnsureSuccessStatusCode();
        var id = (await submitted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        var path = $"/api/consultations/{id}";

        async Task<JsonElement> Assign(HttpClient engineer)
        {
            using var response = await admin.PostAsJsonAsync(path + "/assign",
                new { engineerId = await ConsultationTestAssignment.EngineerIdAsync(engineer) });
            response.EnsureSuccessStatusCode();
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            Assert.Equal("PENDING_ACCEPTANCE", detail.GetProperty("status").GetString());
            var attempt = detail.GetProperty("assignment");
            Assert.Equal(TimeSpan.FromHours(5), attempt.GetProperty("responseDeadline").GetDateTimeOffset() -
                attempt.GetProperty("assignedAt").GetDateTimeOffset());
            return attempt;
        }

        var firstAttempt = await Assign(first);
        var assignmentId = firstAttempt.GetProperty("id").GetInt32();
        const string pendingList = "/api/consultations?pendingAcceptance=true";
        Assert.Contains((await admin.GetFromJsonAsync<JsonElement>(pendingList)).GetProperty("data").EnumerateArray(),
            row => row.GetProperty("id").GetInt32() == id && row.GetProperty("status").GetString() == "PENDING_ACCEPTANCE");
        Assert.DoesNotContain((await second.GetFromJsonAsync<JsonElement>(pendingList)).GetProperty("data").EnumerateArray(),
            row => row.GetProperty("id").GetInt32() == id);
        Assert.Equal(HttpStatusCode.Conflict, (await first.PostAsJsonAsync(path + "/follow-ups",
            new { notes = "Before accepting", contactResult = "Contacted", nextAction = "Survey" })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var old = DateTimeOffset.UtcNow.AddHours(-5);
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Consultations.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(row => row.UpdatedAt, old));
            await db.Set<ConsultationHistory>().Where(x => x.Id == assignmentId).ExecuteUpdateAsync(x => x.SetProperty(row => row.CreatedAt, old));
            await transaction.CommitAsync();
        }

        async Task RunExpiry()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IConsultationRepository>().ExpireAssignmentsAsync(default);
        }

        var late = first.PostAsJsonAsync(path + "/assignment-response", new { assignmentId, accept = true });
        await Task.WhenAll(late, RunExpiry(), RunExpiry());
        Assert.Equal(HttpStatusCode.Conflict, (await late).StatusCode);
        Assert.Equal("Lượt phân công đã hết hạn. Vui lòng liên hệ Admin",
            (await (await late).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var expired = (await admin.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal("NEEDS_REASSIGNMENT", expired.GetProperty("status").GetString());
        Assert.Equal("EXPIRED", expired.GetProperty("assignment").GetProperty("status").GetString());
        Assert.DoesNotContain((await admin.GetFromJsonAsync<JsonElement>(pendingList)).GetProperty("data").EnumerateArray(),
            row => row.GetProperty("id").GetInt32() == id);
        Assert.Single(expired.GetProperty("history").EnumerateArray(), x => x.GetProperty("action").GetString() == "ASSIGNMENT_EXPIRED");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var adminId = await ConsultationTestAssignment.EngineerIdAsync(admin);
            Assert.Equal(1, await db.Notifications.CountAsync(x => x.UserId == adminId && x.Channel == NotificationChannel.WEB &&
                x.Subject == "Yêu cầu tư vấn cần phân công lại" && x.Message.StartsWith($"Yêu cầu tư vấn #{id} ")));
        }

        var secondAttempt = await Assign(second);
        var secondId = secondAttempt.GetProperty("id").GetInt32();
        Assert.NotEqual(assignmentId, secondId);
        using var rejected = await second.PostAsJsonAsync(path + "/assignment-response", new { assignmentId = secondId, accept = false, reason = "Không thể bố trí lịch." });
        rejected.EnsureSuccessStatusCode();
        var rejectedDetail = (await admin.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal("REJECTED", rejectedDetail.GetProperty("assignment").GetProperty("status").GetString());
        Assert.Equal("Không thể bố trí lịch.", rejectedDetail.GetProperty("assignment").GetProperty("reason").GetString());
        var third = await Assign(first);
        using var accepted = await first.PostAsJsonAsync(path + "/assignment-response", new { assignmentId = third.GetProperty("id").GetInt32(), accept = true });
        accepted.EnsureSuccessStatusCode();
        var active = (await admin.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal("IN_PROGRESS", active.GetProperty("status").GetString());
        Assert.Equal("ACCEPTED", active.GetProperty("assignment").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Survey_revisions_preserve_unknown_values_history_and_reject_stale_or_unassigned_writes()
    {
        using var visitor = factory.CreateApiClient();
        var created = await visitor.PostAsJsonAsync("/api/consultations", new
        { customerName = "Survey customer", cropType = "Coffee", preferredChannel = "ONLINE", email = "customer@example.com", farmArea = 4,  phone = "0901234567", farmLocation = "Can Tho", serviceNeed = "Sensors", content = "Survey needed" });
        created.EnsureSuccessStatusCode();
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        using var engineer = await Login("engineer@example.com");
        object Request(int revision, string notes, string image = EvidencePng) => new
        {
            expectedRevision = revision, farmName = "Customer farm", farmLocation = "Can Tho", farmArea = (decimal?)null,
            monitoringNeeds = "Moisture and temperature", notes,
            images = revision == 0 ? new[] { new { contentType = "image/png", dataBase64 = image } } : [],
            zones = new[] { new { name = "North", crop = "Rice", cropAgeDays = 30, symptoms = "", installationLocation = "Along the irrigation canal" } }
        };
        using var assigningAdmin = await Login("admin@example.com");
        await ConsultationTestAssignment.AssignAsync(assigningAdmin, engineer, $"/api/consultations/{id}");
        await ConsultationTestAssignment.SeedStartedSurveyVisitAsync(factory, id);
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PostAsJsonAsync($"/api/consultations/{id}/surveys", Request(0, "Invalid image", "not-base64"))).StatusCode);
        var survey = await engineer.PostAsJsonAsync($"/api/consultations/{id}/surveys", Request(0, "Initial"));
        Assert.Equal(HttpStatusCode.Created, survey.StatusCode);
        var first = (await survey.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, first.GetProperty("revision").GetInt32());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("farmArea").ValueKind);
        Assert.Equal(30, first.GetProperty("zones")[0].GetProperty("cropAgeDays").GetInt32());
        Assert.Equal("Along the irrigation canal", first.GetProperty("zones")[0].GetProperty("installationLocation").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync($"/api/consultations/{id}/surveys", Request(0, "Stale"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await engineer.PostAsJsonAsync($"/api/consultations/{id}/surveys", Request(1, "Updated"))).StatusCode);
        var history = await engineer.GetFromJsonAsync<JsonElement>($"/api/consultations/{id}/surveys");
        Assert.Equal(2, history.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var original = (await engineer.GetFromJsonAsync<JsonElement>($"/api/consultations/{id}/surveys/{first.GetProperty("id").GetInt32()}")).GetProperty("data");
        Assert.Equal("Initial", original.GetProperty("notes").GetString());
        Assert.Equal(EvidencePng, Assert.Single(original.GetProperty("images").EnumerateArray()).GetProperty("dataBase64").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"/api/consultations/{id}/surveys/{first.GetProperty("id").GetInt32()}")).StatusCode);
        using var owner = await Login("owner@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/consultations/{id}/surveys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/consultations/{id}/surveys/{first.GetProperty("id").GetInt32()}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PostAsJsonAsync($"/api/consultations/{id}/surveys", new
        { expectedRevision = 2, farmName = "Farm", farmLocation = "Farm", monitoringNeeds = "Monitoring", zones = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task Administrator_binds_customer_farm_and_survey_reads_follow_current_owner_membership()
    {
        using var visitor = factory.CreateApiClient();
        var response = await visitor.PostAsJsonAsync("/api/consultations", new
        { customerName = "Bound customer", cropType = "Coffee", preferredChannel = "ONLINE", email = "customer@example.com", farmArea = 4,  phone = "0901234567", farmLocation = "Farm", serviceNeed = "Survey", content = "Please survey" });
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        using var engineer = await Login("engineer@example.com");
        using var assigningAdmin = await Login("admin@example.com");
        await ConsultationTestAssignment.AssignAsync(assigningAdmin, engineer, $"/api/consultations/{id}");
        await ConsultationTestAssignment.SeedStartedSurveyVisitAsync(factory, id);
        var survey = await engineer.PostAsJsonAsync($"/api/consultations/{id}/surveys", new
        { expectedRevision = 0, farmName = "Bound farm", farmLocation = "Farm", monitoringNeeds = "Moisture", zones = new[] { new { name = "North", installationLocation = "Edge" } } });
        survey.EnsureSuccessStatusCode();
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        var ownerId = (await owner.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("data").GetProperty("id").GetInt32();
        var farm = await admin.PostAsJsonAsync("/api/farms", new { name = "Bound customer farm" });
        farm.EnsureSuccessStatusCode();
        var farmId = (await farm.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        var binding = new { ownerId, farmId };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync($"/api/consultations/{id}/customer-farm", binding)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync($"/api/consultations/{id}/customer-farm", binding)).StatusCode);
        (await admin.PostAsJsonAsync($"/api/farms/{farmId}/members", new { userId = ownerId })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/consultations/{id}/customer-farm", binding)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/consultations/{id}/surveys")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/consultations/{id}/surveys")).StatusCode);
        var records = await owner.GetFromJsonAsync<JsonElement>($"/api/farms/{farmId}/survey-consultations");
        Assert.Equal(id, Assert.Single(records.GetProperty("data").EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/consultations/{id}")).StatusCode);
        (await admin.DeleteAsync($"/api/farms/{farmId}/members/{ownerId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/consultations/{id}/surveys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/farms/{farmId}/survey-consultations")).StatusCode);
    }

    [Fact]
    public async Task External_dossier_bill_is_reviewed_before_installation_assignment_and_paper_rental()
    {
        using var visitor = factory.CreateApiClient();
        var response = await visitor.PostAsJsonAsync("/api/consultations", new
        { customerName = "Proposal customer", cropType = "Coffee", preferredChannel = "ONLINE", email = "customer@example.com", farmArea = 4,  phone = "0901234567", farmLocation = "Farm", serviceNeed = "Devices", content = "Survey and proposal" });
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        using var engineer = await Login("engineer@example.com");
        using var assigningAdmin = await Login("admin@example.com");
        await ConsultationTestAssignment.AssignAsync(assigningAdmin, engineer, $"/api/consultations/{id}");
        await ConsultationTestAssignment.SeedStartedSurveyVisitAsync(factory, id);
        var surveyResult = await engineer.PostAsJsonAsync($"/api/consultations/{id}/surveys", new
        { expectedRevision = 0, farmName = "Farm", farmLocation = "Can Tho", monitoringNeeds = "Soil moisture", zones = new[] { new { name = "North", installationLocation = "Canal" } } });
        surveyResult.EnsureSuccessStatusCode();
        var survey = (await surveyResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var rentalProduct = await OnlineConsultationReportTests.ImportTestProduct(assigningAdmin, quantity: 3);
        var productId = rentalProduct.PublicContentId!.Value;
        object Proposal(int revision) => new { expectedRevision = revision, surveyId = survey.GetProperty("id").GetInt32(), rentalMonths = 6,
            requestedInstallationAt = DateTimeOffset.UtcNow.AddDays(7), notes = "Agreed monitoring needs",
            lines = new[] { new { surveyZoneId = survey.GetProperty("zones")[0].GetProperty("id").GetInt32(), deviceType = "Soil moisture sensor", quantity = 3, installationLocation = "Canal edge",publicContentId=productId } } };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var products = db.PublicContent.Where(product => product.Id == productId);
            await products.ExecuteUpdateAsync(update => update.SetProperty(product => product.AllowRental, false));

            using var unavailable = await engineer.PostAsJsonAsync($"/api/consultations/{id}/proposals", Proposal(0));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, unavailable.StatusCode);
            Assert.Contains("Sản phẩm cho thuê phải có giá thuê tháng đã công bố.", await unavailable.Content.ReadAsStringAsync());

            await products.ExecuteUpdateAsync(update => update.SetProperty(product => product.AllowRental, true));
        }
        var created = await engineer.PostAsJsonAsync($"/api/consultations/{id}/proposals", Proposal(0));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var firstId = first.GetProperty("id").GetInt32();
        Assert.Equal(3, first.GetProperty("lines")[0].GetProperty("quantity").GetInt32());
        Assert.Equal("Canal edge", first.GetProperty("lines")[0].GetProperty("installationLocation").GetString());
        var firstPath = $"/api/consultations/{id}/proposals/{firstId}";
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(firstPath + "/confirm-deposit", new { note = "Bank receipt" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(firstPath + "/submit-installation", new { })).StatusCode);
        var secondResult = await engineer.PostAsJsonAsync($"/api/consultations/{id}/proposals", Proposal(1));
        secondResult.EnsureSuccessStatusCode();
        var second = (await secondResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var path = $"/api/consultations/{id}/proposals/{second.GetProperty("id").GetInt32()}";
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(firstPath + "/confirm-plan", new { note = "Old plan" })).StatusCode);
        (await engineer.PostAsJsonAsync(path + "/confirm-plan", new { note = "Customer accepted by phone" })).EnsureSuccessStatusCode();
        (await engineer.PostAsJsonAsync(path + "/confirm-deposit", new { note = "External bank receipt REF-42 confirmed" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(path + "/submit-installation", new { })).StatusCode);
        using var owner = await Login("owner@example.com");
        using var admin = await Login("admin@example.com");
        var ownerId = (await owner.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("data").GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/submit-installation", new { })).StatusCode);
        var secondId = second.GetProperty("id").GetInt32();
        object Dossier(int revision) => new { expectedRevision = revision, note = "Agreed outside; bank bill attached", bills = new[] { new { contentType = "image/png", dataBase64 = EvidencePng } }, customer = new { fullName = "Proposal customer", email = "owner@example.com" } };
        var dossierPath = $"/api/installation-dossiers/{secondId}";
        (await engineer.PostAsJsonAsync(dossierPath + "/submit", Dossier(2))).EnsureSuccessStatusCode();
        var submitted = (await engineer.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal("Customer accepted by phone", submitted.GetProperty("planConfirmationNote").GetString());
        Assert.Equal("External bank receipt REF-42 confirmed", submitted.GetProperty("depositConfirmationNote").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(dossierPath + "/submit", Dossier(2))).StatusCode);
        var preserved = (await engineer.GetFromJsonAsync<JsonElement>(firstPath)).GetProperty("data");
        Assert.Equal("DRAFT", preserved.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(dossierPath + "/review", new { expectedRevision = 2, approve = true, note = "Owner cannot approve" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(dossierPath + "/review", new { expectedRevision = 2, approve = false, note = " " })).StatusCode);
        (await admin.PostAsJsonAsync(dossierPath + "/review", new { expectedRevision = 2, approve = false, note = "Clarify farm information" })).EnsureSuccessStatusCode();
        var returned = (await engineer.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal("RETURNED", returned.GetProperty("status").GetString());
        Assert.Equal("Clarify farm information", returned.GetProperty("dossierReviewNote").GetString());
        var revisedResult = await engineer.PostAsJsonAsync($"/api/consultations/{id}/proposals", Proposal(2));
        revisedResult.EnsureSuccessStatusCode();
        var revisedId = (await revisedResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        var revisedPath = $"/api/consultations/{id}/proposals/{revisedId}";
        (await engineer.PostAsJsonAsync(revisedPath + "/confirm-plan", new { note = "Revised plan accepted" })).EnsureSuccessStatusCode();
        (await engineer.PostAsJsonAsync(revisedPath + "/confirm-deposit", new { note = "Deposit confirmed for revised plan" })).EnsureSuccessStatusCode();
        (await engineer.PostAsJsonAsync($"/api/installation-dossiers/{revisedId}/submit", Dossier(3))).EnsureSuccessStatusCode();
        var approvedResult = await admin.PostAsJsonAsync($"/api/installation-dossiers/{revisedId}/review", new { expectedRevision = 3, approve = true, note = "Farm and bill verified" });
        approvedResult.EnsureSuccessStatusCode();
        var linked = (await admin.GetFromJsonAsync<JsonElement>($"/api/consultations/{id}")).GetProperty("data");
        var farmId = linked.GetProperty("farmId").GetInt32();
        Assert.Equal(ownerId, linked.GetProperty("ownerId").GetInt32());
        (await owner.GetAsync(path)).EnsureSuccessStatusCode();
        var newId = (await approvedResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("installationRequestId").GetInt32();
        var requestPath = $"/api/installation-requests/{newId}";
        Assert.Equal("APPROVED", (await admin.GetFromJsonAsync<JsonElement>(requestPath)).GetProperty("data").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/installation-requests/{newId}/return", new { note = "Already reviewed" })).StatusCode);
        var technicianEmail = $"install-tech-{Guid.NewGuid():N}@example.com";
        var technicianResult = await factory.CreateFixtureUserAsync(admin, new { email = technicianEmail, fullName = "Installation technician", password = "Test-password-123!", roles = new[] { "Technician" } });
        technicianResult.EnsureSuccessStatusCode();
        var technicianId = (await technicianResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        using var technician = await Login(technicianEmail);
        var appointment = DateTimeOffset.UtcNow.AddDays(8);
        var jobRequest = new { technicianId, scheduledAt = appointment, note = "Customer appointment agreed" };
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync($"/api/installation-requests/{newId}/jobs", jobRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/installation-requests/{newId}/jobs", new { technicianId = ownerId, scheduledAt = appointment, note = "Wrong role" })).StatusCode);
        var jobResult = await admin.PostAsJsonAsync($"/api/installation-requests/{newId}/jobs", jobRequest);
        Assert.Equal(HttpStatusCode.Created, jobResult.StatusCode);
        var job = (await jobResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var jobId = job.GetProperty("id").GetInt32();
        var jobPath = $"/api/installation-jobs/{jobId}";
        Assert.Equal("ASSIGNED", job.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/installation-requests/{newId}/jobs", jobRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync($"/api/farms/{farmId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await technician.GetAsync(jobPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(jobPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(jobPath + "/start", new { expectedRevision = 1 })).StatusCode);
        (await technician.PostAsJsonAsync(jobPath + "/start", new { expectedRevision = 1 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(jobPath + "/start", new { expectedRevision = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(jobPath + "/assignment", new { expectedRevision = 1, technicianId, scheduledAt = appointment, note = "Stale assignment" })).StatusCode);
        var secondEmail = $"install-tech-{Guid.NewGuid():N}@example.com";
        var secondTechResult = await factory.CreateFixtureUserAsync(admin, new { email = secondEmail, fullName = "Replacement technician", password = "Test-password-123!", roles = new[] { "Technician" } });
        secondTechResult.EnsureSuccessStatusCode();
        var secondTechId = (await secondTechResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        using var secondTech = await Login(secondEmail);
        Assert.Equal(HttpStatusCode.Forbidden, (await secondTech.GetAsync(jobPath)).StatusCode);
        var changed = await admin.PostAsJsonAsync(jobPath + "/assignment", new { expectedRevision = 2, technicianId = secondTechId, scheduledAt = appointment.AddDays(1), note = "Original technician unavailable" });
        changed.EnsureSuccessStatusCode();
        var changedJob = (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(3, changedJob.GetProperty("revision").GetInt32());
        Assert.Equal(3, changedJob.GetProperty("history").GetArrayLength());
        Assert.Equal("ASSIGNED", changedJob.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(jobPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PostAsJsonAsync(jobPath + "/start", new { expectedRevision = 3 })).StatusCode);
        (await secondTech.PostAsJsonAsync(jobPath + "/start", new { expectedRevision = 3 })).EnsureSuccessStatusCode();
        var zoneResult = await admin.PostAsJsonAsync($"/api/farms/{farmId}/zones", new { name = "Installed zone" });
        zoneResult.EnsureSuccessStatusCode();
        var zoneId = (await zoneResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        var nodes = new List<int>();
        for (var n = 0; n < 3; n++)
        {
            var node = await admin.PostAsJsonAsync("/api/sensor-nodes", new { zoneId, deviceCode = $"installed-{Guid.NewGuid():N}", name = "Installed sensor", status = "ONLINE" });
            node.EnsureSuccessStatusCode();
            nodes.Add((await node.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32());
        }
        var proposalLineId = changedJob.GetProperty("lines")[0].GetProperty("id").GetInt32();
        var allocation = new { expectedRevision = 4, note = "Prepared devices for this installation", devices = nodes.Select(nodeId => new { proposalLineId, sensorNodeId = nodeId }).ToArray() };
        Assert.Equal(HttpStatusCode.Forbidden, (await secondTech.PutAsJsonAsync(jobPath + "/devices", allocation)).StatusCode);
        (await admin.PutAsJsonAsync(jobPath + "/devices", allocation)).EnsureSuccessStatusCode();
        var allocated = (await secondTech.GetFromJsonAsync<JsonElement>(jobPath + "/devices")).GetProperty("data");
        Assert.Equal(3, allocated.GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(jobPath + "/devices")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(jobPath + "/devices", allocation)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await secondTech.PostAsJsonAsync(jobPath + "/reports", new { expectedRevision = 5, notes = "Wrong device set",
            devices = nodes.Select(nodeId => new { proposalLineId, sensorNodeId = nodeId + 1000000, installationLocation = "Canal edge", accessoriesChecked = true,
                connectivityPassed = true, operationPassed = true, testResults = "Reading received" }).ToArray() })).StatusCode);
        object Report(int revision, bool connectivityPassed = true) => new { expectedRevision = revision,paperwork=new {contract=new[]{new{contentType="image/png",dataBase64=EvidencePng}},handover=new[]{new{contentType="image/png",dataBase64=EvidencePng}}}, notes = "Devices tested and handover demonstrated", issues = connectivityPassed ? null : "Sensor readings did not reach the gateway",
            images = connectivityPassed ? Array.Empty<object>() : new object[] { new { contentType = "image/png", dataBase64 = EvidencePng } },
            devices = nodes.Select(nodeId => new { proposalLineId, sensorNodeId = nodeId, installationLocation = "Canal edge",
                accessoriesChecked = true, connectivityPassed, operationPassed = true, testResults = connectivityPassed ? "Live sensor reading received" : "Gateway received no readings" }).ToArray() };
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PostAsJsonAsync(jobPath + "/reports", Report(5))).StatusCode);
        var reportResult = await secondTech.PostAsJsonAsync(jobPath + "/reports", Report(5, connectivityPassed: false));
        Assert.Equal(HttpStatusCode.Created, reportResult.StatusCode);
        var reportId = (await reportResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(jobPath + "/approve", new { expectedRevision = 6, reportId, note = "Owner has not confirmed the handover" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await secondTech.PostAsJsonAsync(jobPath + "/confirm-handover", new { expectedRevision = 6, reportId, note = "Cannot self-confirm" })).StatusCode);
        (await owner.PostAsJsonAsync(jobPath + "/confirm-handover", new { expectedRevision = 6, reportId, note = "Handover received" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync(jobPath + "/approve", new { expectedRevision = 7, reportId, note = "Cannot approve failed connectivity" })).StatusCode);
        var rejectedJob = (await admin.GetFromJsonAsync<JsonElement>(jobPath)).GetProperty("data");
        Assert.Equal("OWNER_CONFIRMED", rejectedJob.GetProperty("status").GetString());
        Assert.Equal(7, rejectedJob.GetProperty("revision").GetInt32());
        var rentalNow = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var rentalStart=FarmMonitoring.Domain.Entities.OperationalRules.RentalStart(rentalNow);
        var rentalDates = new { startAt = rentalStart, endAt = rentalStart.AddMonths(6), note = "Confirmed rental agreement" };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(jobPath + "/rental-contract", rentalDates)).StatusCode);
        (await admin.PostAsJsonAsync(jobPath + "/return", new { expectedRevision = 7, reportId, note = "Repeat connectivity checks" })).EnsureSuccessStatusCode();
        var correctedResult = await secondTech.PostAsJsonAsync(jobPath + "/reports", Report(8));
        correctedResult.EnsureSuccessStatusCode();
        var correctedId = (await correctedResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(jobPath + "/confirm-handover", new { expectedRevision = 9, reportId, note = "Stale report" })).StatusCode);
        (await owner.PostAsJsonAsync(jobPath + "/confirm-handover", new { expectedRevision = 9, reportId = correctedId, note = "Corrected installation accepted" })).EnsureSuccessStatusCode();
        var finalApproval = await admin.PostAsJsonAsync(jobPath + "/approve", new { expectedRevision = 10, reportId = correctedId, note = "Verified installation" });
        finalApproval.EnsureSuccessStatusCode();
        Assert.Equal("APPROVED", (await finalApproval.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("status").GetString());
        var originalReport = (await owner.GetFromJsonAsync<JsonElement>(jobPath + $"/reports/{reportId}")).GetProperty("data");
        Assert.Equal("Repeat connectivity checks", originalReport.GetProperty("reviewNote").GetString());
        Assert.Equal(3, originalReport.GetProperty("devices").GetArrayLength());
        Assert.All(originalReport.GetProperty("devices").EnumerateArray(), device => Assert.False(device.GetProperty("connectivityPassed").GetBoolean()));
        Assert.Equal("Sensor readings did not reach the gateway", originalReport.GetProperty("issues").GetString());
        Assert.Equal(EvidencePng, Assert.Single(originalReport.GetProperty("images").EnumerateArray()).GetProperty("dataBase64").GetString());
        var correctedReport = (await owner.GetFromJsonAsync<JsonElement>(jobPath + $"/reports/{correctedId}")).GetProperty("data");
        Assert.Empty(correctedReport.GetProperty("images").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(jobPath + $"/reports/{reportId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await secondTech.PostAsJsonAsync(jobPath + "/reports", Report(11))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(jobPath + "/rental-contract", rentalDates)).StatusCode);
        int rentalId;
        await using(var rentalScope=factory.Services.CreateAsyncScope()) rentalId=await rentalScope.ServiceProvider.GetRequiredService<AppDbContext>().RentalContracts.Where(x=>x.InstallationJobId==jobId).Select(x=>x.Id).SingleAsync();
        var rental=(await admin.GetFromJsonAsync<JsonElement>($"/api/rental-contracts/{rentalId}")).GetProperty("data");
        var rentalPath = $"/api/rental-contracts/{rental.GetProperty("id").GetInt32()}";
        Assert.Equal("DRAFT", rental.GetProperty("status").GetString());
        Assert.Equal(3, rental.GetProperty("devices").GetArrayLength());
        Assert.All(rental.GetProperty("devices").EnumerateArray(), device => Assert.Equal("Canal edge", device.GetProperty("installationLocation").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(jobPath + "/rental-contract", rentalDates)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await secondTech.GetAsync(rentalPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync(rentalPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(rentalPath + "/activate", new { expectedRevision = 1, note = "Owner cannot activate" })).StatusCode);
        var activated = await admin.PostAsJsonAsync(rentalPath + "/activate", new { expectedRevision = 1, note = "Start agreed rental" });
        Assert.Equal(HttpStatusCode.Conflict,activated.StatusCode);
        await MonitorRentals(rentalStart);
        Assert.Equal("DRAFT", (await owner.GetFromJsonAsync<JsonElement>(rentalPath)).GetProperty("data").GetProperty("status").GetString());
        var agreedStart = rentalStart.AddDays(2);
        // The paper agreement counts calendar months from the local start date in Vietnam.
        var agreedEnd = agreedStart.ToOffset(TimeSpan.FromHours(7)).AddMonths(6).ToUniversalTime();
        var dateConfirmation = new { expectedRevision = 1, startAt = agreedStart, note = "Customer confirmed delayed start" };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(rentalPath + "/confirm-start", dateConfirmation)).StatusCode);
        (await admin.PostAsJsonAsync(rentalPath + "/confirm-start", dateConfirmation)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(rentalPath + "/confirm-start", dateConfirmation)).StatusCode);
        var scheduledRental = (await owner.GetFromJsonAsync<JsonElement>(rentalPath)).GetProperty("data");
        Assert.Equal(agreedStart, scheduledRental.GetProperty("startAt").GetDateTimeOffset());
        Assert.Equal(agreedEnd, scheduledRental.GetProperty("endAt").GetDateTimeOffset());
        await MonitorRentals(agreedStart.AddSeconds(-1));
        Assert.Equal("DRAFT", (await owner.GetFromJsonAsync<JsonElement>(rentalPath)).GetProperty("data").GetProperty("status").GetString());
        await MonitorRentals(agreedStart);
        Assert.Equal("ACTIVE", (await owner.GetFromJsonAsync<JsonElement>(rentalPath)).GetProperty("data").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(rentalPath + "/activate", new { expectedRevision = 1, note = "Duplicate activation" })).StatusCode);
        async Task MonitorRentals(DateTimeOffset now)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IRentalRepository>().MonitorAsync(now, 7, 100, CancellationToken.None);
        }
        async Task<int> NotificationCount()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.CountAsync();
        }
        var beforeWarning = await NotificationCount();
        await MonitorRentals(agreedEnd.AddDays(-2));
        var afterWarning = await NotificationCount();
        Assert.True(afterWarning > beforeWarning);
        await using (var warningScope = factory.Services.CreateAsyncScope())
        {
            var message = $"Hợp đồng thuê #{rentalId} sẽ hết hạn vào {agreedEnd:O}.";
            Assert.True(await warningScope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications
                .AnyAsync(x => x.Subject == "Hợp đồng thuê sắp hết hạn" && x.Message == message));
        }
        await MonitorRentals(agreedEnd.AddDays(-2));
        Assert.Equal(afterWarning, await NotificationCount());
        await MonitorRentals(agreedEnd.AddSeconds(1));
        var afterExpiry = await NotificationCount();
        Assert.True(afterExpiry > afterWarning);
        await MonitorRentals(agreedEnd.AddSeconds(1));
        Assert.Equal(afterExpiry, await NotificationCount());
        var expiredRental = (await owner.GetFromJsonAsync<JsonElement>(rentalPath)).GetProperty("data");
        Assert.Equal("EXPIRED", expiredRental.GetProperty("status").GetString());
        Assert.Equal(4, expiredRental.GetProperty("revision").GetInt32());
        Assert.All(expiredRental.GetProperty("devices").EnumerateArray(), device => Assert.Equal(JsonValueKind.Null, device.GetProperty("returnedAt").ValueKind));
        var extendedEnd = agreedEnd.AddMonths(1);
        var extension = await admin.PostAsJsonAsync(rentalPath + "/extend", new { expectedRevision = 4, endAt = extendedEnd, note = "External renewal confirmed" });
        extension.EnsureSuccessStatusCode();
        Assert.Equal(extendedEnd, (await extension.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("endAt").GetDateTimeOffset());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(rentalPath + "/extend", new { expectedRevision = 2, endAt = extendedEnd.AddMonths(1), note = "Stale renewal" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(rentalPath + "/end", new { expectedRevision = 5, note = "Devices still on farm", devicesReturned = false })).StatusCode);
        var ended = await admin.PostAsJsonAsync(rentalPath + "/end", new { expectedRevision = 5, note = "All devices physically returned", devicesReturned = true });
        ended.EnsureSuccessStatusCode();
        var endedRental = (await owner.GetFromJsonAsync<JsonElement>(rentalPath)).GetProperty("data");
        Assert.Equal("ENDED", endedRental.GetProperty("status").GetString());
        Assert.All(endedRental.GetProperty("devices").EnumerateArray(), device => Assert.NotEqual(JsonValueKind.Null, device.GetProperty("returnedAt").ValueKind));
        Assert.Equal(6, endedRental.GetProperty("history").GetArrayLength());
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>(jobPath + "/devices")).GetProperty("data").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(rentalPath + "/extend", new { expectedRevision = 6, endAt = extendedEnd.AddMonths(1), note = "Cannot renew returned devices" })).StatusCode);
        (await admin.DeleteAsync($"/api/farms/{farmId}/members/{ownerId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(rentalPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(requestPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(jobPath)).StatusCode);
    }

    [Fact]
    public async Task Invalid_public_request_does_not_create_a_consultation()
    {
        using var visitor = factory.CreateApiClient();
        var response = await visitor.PostAsJsonAsync("/api/consultations", new
        { customerName = " ", phone = "bad", email = "bad", farmLocation = " ", farmArea = -1, serviceNeed = " ", content = " " });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var messages = body.GetProperty("errors").EnumerateArray().Select(x => x.GetProperty("message").GetString()).ToArray();
        Assert.Contains("Vui lòng nhập tên khách hàng.", messages);
        Assert.Contains("Email không đúng định dạng.", messages);
        Assert.Contains("Số điện thoại không đúng định dạng.", messages);
    }
}

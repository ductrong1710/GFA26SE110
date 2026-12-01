using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

// Reuse the acceptance fixture; each HTTP request owns a separate DI scope/DbContext.
public sealed partial class Mf03AcceptanceTests
{
    private static async Task<HttpResponseMessage[]> Race(params Func<Task<HttpResponseMessage>>[] actions)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = actions.Select(async action => { await start.Task; return await action(); }).ToArray();
        start.SetResult();
        return await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));
    }
    private static async Task OneWinner(HttpResponseMessage[] replies)
    {
        Assert.Single(replies, x => x.IsSuccessStatusCode);
        var loser = Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Conflict);
        var body = await loser.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
        var text = body.ToString();
        Assert.DoesNotContain("SELECT ", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Npgsql", text, StringComparison.OrdinalIgnoreCase);
    }
    private static async Task<HttpResponseMessage> Keyed(HttpClient client, string path, object body, string key)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, path);
        message.Headers.Add("Idempotency-Key", key);
        message.Content = JsonContent.Create(body);
        return await client.SendAsync(message);
    }

    [Fact]
    public async Task Independent_command_keys_cannot_duplicate_execution_or_report()
    {
        var (f, job, plan) = await Quote();
        using var tech = await Login(f.TechnicianBId);
        var executionKeys = new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") };
        var execution = await Race(executionKeys.Select(key => (Func<Task<HttpResponseMessage>>)(() =>
            Keyed(tech, $"/api/operations/service-plans/{plan}/execute", new ExecuteServicePlan(3, [Image]), key))).ToArray());
        await OneWinner(execution);
        var reportKeys = new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") };
        var reports = await Race(reportKeys.Select(key => (Func<Task<HttpResponseMessage>>)(() =>
            Keyed(tech, Reports(job), Report(4, plan), key))).ToArray());
        await OneWinner(reports);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.ServiceReports.CountAsync(x => x.JobId == job));
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.PLAN_EXECUTED));
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.REPORT_SUBMITTED));
        Assert.Equal(1, await db.Set<Mf03CommandReceipt>().CountAsync(x => executionKeys.Contains(x.RequestKey)));
        Assert.Equal(1, await db.Set<Mf03CommandReceipt>().CountAsync(x => reportKeys.Contains(x.RequestKey)));
        Assert.Equal(5, (await db.ServiceJobs.SingleAsync(x => x.Id == job)).Revision);
    }

    [Fact]
    public async Task Opposite_quote_decisions_have_one_receipt_and_one_audit_transition()
    {
        var (f, job, plan) = await Quote(1000);
        using var owner = await Login(f.OwnerAId);
        var keys = new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") };
        var replies = await Race(
            () => Decide(owner, plan, new OwnerPlanDecision(3, true, "Approve this price"), keys[0]),
            () => Decide(owner, plan, new OwnerPlanDecision(3, false, "Reject this price"), keys[1]));
        await OneWinner(replies);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await db.ServicePlans.SingleAsync(x => x.Id == plan);
        Assert.Equal(replies[0].IsSuccessStatusCode ? ServicePlanStatus.APPROVED : ServicePlanStatus.REJECTED, saved.Status);
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job &&
            (x.Action == ServiceJobAction.OWNER_QUOTE_APPROVED || x.Action == ServiceJobAction.OWNER_QUOTE_REJECTED)));
        Assert.Equal(1, await db.Set<Mf03CommandReceipt>().CountAsync(x => keys.Contains(x.RequestKey)));
        Assert.Equal(4, (await db.ServiceJobs.SingleAsync(x => x.Id == job)).Revision);
    }

    [Fact]
    public async Task Successful_confirmation_receipt_cannot_replay_after_owner_membership_removed()
    {
        var (f, job, _, report) = await Submitted();
        using var owner = await Login(f.OwnerAId);
        var key = Guid.NewGuid().ToString("N");
        var body = new ServiceReportDecisionRequest(5, report, "Verified operation");
        var path = $"/api/service-jobs/{job}/confirm-operation";
        await Data(await Keyed(owner, path, body, key));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.UserFarms.Where(x => x.UserId == f.OwnerAId && x.FarmId == f.FarmAId).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Keyed(owner, path, body, key)).StatusCode);
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.OWNER_CONFIRMED));
        Assert.Equal(1, await db.Set<Mf03CommandReceipt>().CountAsync(x => x.RequestKey == key));
    }
}

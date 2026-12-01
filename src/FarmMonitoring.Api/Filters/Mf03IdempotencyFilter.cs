using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.TechnicalSupport;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FarmMonitoring.Api.Filters;
// Receipts store resource references only. Replay re-reads with current scope checks;
// it never stores evidence payloads, tokens or serialized historical job responses.
public sealed class Mf03IdempotencyFilter(IMf03Commands commands, ICurrentUser current, IServiceProvider services) : IAsyncActionFilter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Reference(string Kind, int Id, int Parent = 0, bool Accepted = false);
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext; var path = (http.Request.Path.Value ?? "").TrimEnd('/').ToLowerInvariant();
        var enabled = path.StartsWith("/api/service-jobs/") || path.StartsWith("/api/device-incidents") || path.StartsWith("/api/maintenance-schedules") || path.StartsWith("/api/operations/service-") || path.Contains("/reschedule-requests");
        if (!enabled || http.Request.Method is not ("POST" or "PUT") || !http.Request.Headers.TryGetValue("Idempotency-Key", out var header)) { await next(); return; }
        if (current.UserId is not int actor) { await next(); return; }
        if (header.Count != 1) throw new FluentValidation.ValidationException("Supply exactly one Idempotency-Key.");
        var arguments = context.ActionArguments.Where(x => x.Value is not CancellationToken).OrderBy(x => x.Key, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Value);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(arguments, Json))));
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        IActionResult? originalResult = null;
        var result = await commands.RunAsync(actor, http.Request.Method + ":" + path, header.ToString(), hash, async () =>
        {
            var executed = await next();
            if (executed.Exception is not null && !executed.ExceptionHandled) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(executed.Exception).Throw();
            var obj = executed.Result as ObjectResult ?? throw new InvalidOperationException("Workflow response must be an object.");
            originalResult = obj;
            var json = JsonSerializer.Serialize(obj.Value, Json);
            if (obj.StatusCode is < 200 or >= 300) return new Mf03CommandResult(json, obj.StatusCode.Value, "");
            using var document = JsonDocument.Parse(json); var root = document.RootElement;
            var data = root.TryGetProperty("data", out var value) ? value : root;
            int Number(string name) => data.TryGetProperty(name, out var n) ? n.GetInt32() : 0;
            Reference reference;
            if (path.Contains("/reschedule-requests")) reference = new(parts[1] == "service-jobs" ? "service-visits" : "installation-visits", int.Parse(parts[2]));
            else if (path.Contains("/supply-requests")) reference = new("supplies", int.Parse(parts[2]));
            else if (path.StartsWith("/api/operations/")) reference = new("plans", data[0].GetProperty("jobId").GetInt32());
            else if (path.EndsWith("/accept") || path.EndsWith("/reject")) reference = new("decision", Number("jobId"), Accepted: path.EndsWith("/accept"));
            else if (path.EndsWith("/reports")) reference = new("report", Number("id"), int.Parse(parts[2]));
            else if (path.StartsWith("/api/maintenance-schedules")) reference = new("maintenance", Number("id"));
            else if (path.StartsWith("/api/device-incidents") && !path.EndsWith("/jobs")) reference = new("incident", Number("id"));
            else reference = new("job", Number("id"));
            return new Mf03CommandResult(json, obj.StatusCode ?? 200, JsonSerializer.Serialize(reference, Json));
        }, async stored =>
        {
            var r = JsonSerializer.Deserialize<Reference>(stored, Json)!; var ct = http.RequestAborted;
            var operations = services.GetRequiredService<OperationsService>();
            object data = r.Kind switch
            {
                "job" => await services.GetRequiredService<ServiceJobService>().GetAsync(r.Id, ct),
                "incident" => await services.GetRequiredService<DeviceIncidentService>().GetAsync(r.Id, ct),
                "maintenance" => await services.GetRequiredService<MaintenanceScheduleService>().GetAsync(r.Id, ct),
                "report" => await services.GetRequiredService<ServiceReportService>().GetAsync(r.Parent, r.Id, ct),
                "plans" => await operations.PlansAsync(actor, r.Id, ct),
                "supplies" => await operations.SuppliesAsync(actor, r.Id, ct),
                "service-visits" => await operations.ReschedulesAsync(actor, "service-jobs", r.Id, ct),
                "installation-visits" => await operations.ReschedulesAsync(actor, "installation-jobs", r.Id, ct),
                "decision" => new { jobId = r.Id, accepted = r.Accepted },
                _ => throw new InvalidOperationException("Invalid receipt resource.")
            };
            return new Mf03CommandResult(JsonSerializer.Serialize(ApiResponse<object>.Ok(data), Json), 200, stored);
        }, http.RequestAborted);
        // Keep MVC's CreatedAtAction processing (including Location) on the first response.
        if (originalResult is not null) { context.Result = originalResult; return; }
        var reference = JsonSerializer.Deserialize<Reference>(result.Reference, Json)!;
        if (result.StatusCode == 201 && reference.Kind is "incident" or "job")
        {
            context.Result = new CreatedAtActionResult("Get", reference.Kind == "incident" ? "DeviceIncidents" : "ServiceJobs",
                new { id = reference.Id }, JsonSerializer.Deserialize<JsonElement>(result.Json, Json));
            return;
        }
        context.Result = new ContentResult { Content = result.Json, ContentType = "application/json", StatusCode = result.StatusCode };
    }
}

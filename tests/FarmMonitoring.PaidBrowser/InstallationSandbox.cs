using System.Net;
using System.Net.Http.Json;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using FarmMonitoring.IntegrationTests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Npgsql;

// This assembly is a test executable. The normal API has no reference to it.
public sealed class InstallationSandbox(int jobId, HttpClient device)
{
    public int JobId => jobId;
    public Guid Execution { get; } = Guid.NewGuid();
    public Guid Sync { get; } = Guid.NewGuid();
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public static async Task<int> RunAsync(string webRoot)
    {
        var source = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION"));
        if (Environment.GetEnvironmentVariable("SMARTFARM_AUTOMATED_TEST") != "1" ||
            Environment.GetEnvironmentVariable("SMARTFARM_DISPOSABLE_POSTGRES_RUN") != "1" ||
            source.Host != "127.0.0.1" || source.Port == 5432 || source.Username != "auth_test" ||
            source.Database != "postgres" || !File.Exists(Path.Combine(webRoot, "index.html")))
            throw new InvalidOperationException("Use Test-Postgres.ps1 -InstallationSandbox.");
        Environment.SetEnvironmentVariable("SMARTFARM_TEST_RUN_ID", Guid.NewGuid().ToString("N"));
        using var files = new PhysicalFileProvider(webRoot);
        await InstallationBrowserFixture.RunAsync((builder, id, client) =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddSingleton(new InstallationSandbox(id, client));
                services.AddSingleton<IStartupFilter>(new LocalUi(files, id));
                services.AddControllers().AddApplicationPart(typeof(InstallationMockController).Assembly);
                services.AddSingleton<IPayOsClient>(sp => new BrowserPayOsMock(false, sp.GetRequiredService<TimeProvider>()));
                services.AddScoped<ITokenService, BrowserTokenService>();
            });
        }, async id =>
        {
            Console.WriteLine($"Sandbox ready at http://127.0.0.1:5191/app/installation-jobs/{id}?work=tests");
            Console.WriteLine("Disposable data only. Stop with Ctrl+C or create the stop file indicated below. Expires after two hours.");
            var stop = Path.Combine(Directory.GetParent(webRoot)!.FullName, "stop-sandbox");
            Console.WriteLine(stop);
            var until = DateTime.UtcNow.AddHours(2);
            while (!File.Exists(stop) && DateTime.UtcNow < until) await Task.Delay(1000);
        });
        return 0;
    }

    private sealed class LocalUi(IFileProvider files, int jobId) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (ctx, run) =>
            {
                if (ctx.Request.Host.Value != "127.0.0.1:5191" ||
                    ctx.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip) ||
                    (ctx.Request.Headers.Origin.Count > 0 && ctx.Request.Headers.Origin != "http://127.0.0.1:5191"))
                {
                    ctx.Response.StatusCode = 403;
                    return;
                }
                ctx.Response.Headers.CacheControl = "no-store";
                ctx.Response.Headers["X-Frame-Options"] = "DENY";
                ctx.Response.Headers["Content-Security-Policy"] = "connect-src 'self'; form-action 'self'; frame-ancestors 'none'";
                if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path == "/sandbox-job")
                {
                    ctx.Response.Redirect($"/app/installation-jobs/{jobId}?work=tests");
                    return;
                }
                if (HttpMethods.IsGet(ctx.Request.Method) && !ctx.Request.Path.StartsWithSegments("/api") &&
                    !Path.HasExtension(ctx.Request.Path.Value))
                    ctx.Request.Path = "/index.html";
                await run();
            });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
            next(app);
        };
    }

    public async Task<InstallationTestDeviceResponse> SendAsync(int id, string action,
        InstallationTestRecord[]? records = null, string[]? keys = null)
    {
        // The fixture device client belongs to the in-memory TestServer. No external Pi is contacted.
        using var response = await device.PostAsJsonAsync($"/api/device/installation-tests/{id}/events",
            new InstallationTestDeviceEvent(Execution, action, Sync, records, keys));
        if (!response.IsSuccessStatusCode) throw new ConflictException("Không đồng bộ được mẫu thử. Hãy kiểm tra lại cấu hình nhiệm vụ mẫu.");
        return (await response.Content.ReadFromJsonAsync<ApiResponse<InstallationTestDeviceResponse>>())!.Data;
    }
}

[ApiController]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[Route("api/installation-jobs/{jobId:int}/field-work/tests/mock")]
public sealed class InstallationMockController(InstallationSandbox fixture, IInstallationFieldRepository field,
    AppDbContext db, ICurrentUser user, TimeProvider clock, IWebHostEnvironment environment) : ControllerBase
{
    public sealed record RequestVersion(int ExpectedRevision);

    [HttpPost]
    public async Task<ApiResponse<InstallationTestView>> Create(int jobId, RequestVersion input, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (environment.EnvironmentName != "Testing" || jobId != fixture.JobId ||
            !connection.Database.StartsWith("farm_auth_tests_", StringComparison.Ordinal) ||
            !new DatabaseOptions { ConnectionString = connection.ConnectionString }.IsTestConnection())
            throw new NotFoundException("Không tìm thấy nhiệm vụ mẫu.");
        var actor = user.UserId ?? throw AccessDeniedException.OutsideScope();
        await fixture.Gate.WaitAsync(ct);
        try
        {
            var work = await field.GetAsync(jobId, actor, clock.GetUtcNow(), ct);
            if (!work.CanWork || work.CanReview) throw AccessDeniedException.OutsideScope();
            if (work.Revision != input.ExpectedRevision) throw new ConflictException("Hãy tải lại nhiệm vụ mẫu.");
            var prior = (await field.TestsAsync(jobId, actor, clock.GetUtcNow(), ct)).FirstOrDefault();
            if (prior is not null && prior.ExecutionId != fixture.Execution)
                throw new ConflictException("Nhiệm vụ đã có lần kiểm thử khác.");
            var test = await field.PrepareTestAsync(jobId, actor, new(fixture.Execution, input.ExpectedRevision), clock.GetUtcNow(), ct);
            if (test.State == InstallationTestState.Synchronized) return ApiResponse<InstallationTestView>.Ok(test);
            if (test.State == InstallationTestState.Prepared)
            {
                // Seed only the synthetic timing window on this isolated test attempt.
                // Do not send flight-start/end events or write pass flags or operational readings.
                var seeded = await new InstallationTestAttemptStore(db).TransitionAsync(test.Id,
                    (row, lifecycle) => row.InstallationJobId == jobId && row.ExecutionId == fixture.Execution &&
                        lifecycle.RecordFlightStart(test.PreparedAt) && lifecycle.RecordFlightEnd(fixture.Sync, test.PreparedAt), ct);
                if (!seeded) throw new ConflictException("Không thể khởi tạo lượt mẫu.");
            }
            await fixture.SendAsync(test.Id, "sync-start");
            var versions = test.Snapshot.Configurations.ToDictionary(c => c.Id);
            var samples = test.Snapshot.Channels.Select(c => new InstallationTestRecord(
                $"mock-{test.Id}-{c.Id}", c.ConfigurationId, versions[c.ConfigurationId].Hash, c.SerialId,
                c.Code, $"mock-{test.Id}-{c.SerialId}", c.Measurement switch
                {
                    "air_temperature" => 26.5m,
                    "air_humidity" => 64m,
                    _ => throw new ConflictException("Kênh nằm ngoài bộ dữ liệu mẫu DHT11.")
                }, test.PreparedAt)).ToArray();
            var receipt = await fixture.SendAsync(test.Id, "records", samples);
            if (receipt.ReceiptKeys.Length != samples.Length ||
                !samples.Select(s => s.Key).ToHashSet(StringComparer.Ordinal).SetEquals(receipt.ReceiptKeys))
                throw new ConflictException("Biên nhận dữ liệu mẫu không khớp.");
            var result = await fixture.SendAsync(test.Id, "sync-complete", keys: receipt.ReceiptKeys);
            return ApiResponse<InstallationTestView>.Ok(result.Attempt);
        }
        finally { fixture.Gate.Release(); }
    }
}

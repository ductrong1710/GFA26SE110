using System.Diagnostics;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.IntegrationTests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

internal static class UpgradeRehearsal
{
    public const string PreviousMigration = "20261207120000_Mf01ReturnVisitScope";

    public static async Task<int> RunAsync(ApiFactory factory, ProcessStartInfo runner, string baseline, Action startCurrent)
    {
        var outputIndex = runner.ArgumentList.IndexOf("--output") + 1;
        var output = runner.ArgumentList[outputIndex];
        async Task<int> RunStage(string stage)
        {
            runner.Environment["E2E_UPGRADE_STAGE"] = stage;
            runner.ArgumentList[outputIndex] = Path.Combine(output, stage);
            using var process = Process.Start(runner)!;
            await process.WaitForExitAsync();
            return process.ExitCode;
        }

        var mailDirectory = Path.Combine(runner.Environment["E2E_MAILBOX"]!, "baseline");
        Directory.CreateDirectory(mailDirectory);
        var mailbox = new ProcessStartInfo("node") { WorkingDirectory = runner.WorkingDirectory };
        mailbox.ArgumentList.Add("e2e/test-mailbox.js");
        mailbox.Environment["E2E_MAILBOX"] = mailDirectory;
        mailbox.Environment["SMARTFARM_TEST_SMTP_PORT"] = "5190";
        using var mail = Process.Start(mailbox)!;
        try
        {
            await WaitReadyAsync(mail, () => Task.FromResult(File.Exists(Path.Combine(mailDirectory, "ready"))));
            var root = Path.Combine(baseline, "backend", "src", "FarmMonitoring.Api");
            var api = new ProcessStartInfo("dotnet") { WorkingDirectory = root };
            api.ArgumentList.Add(Path.Combine(root, "bin", "Release", "net10.0", "FarmMonitoring.Api.dll"));
            api.ArgumentList.Add("--urls=http://127.0.0.1:5191");
            api.ArgumentList.Add("--HttpsRedirection:Enabled=false");
            api.Environment["ASPNETCORE_ENVIRONMENT"] = api.Environment["DOTNET_ENVIRONMENT"] = "Testing";
            api.Environment["SMARTFARM_TEST_SMTP_PORT"] = "5190";
            api.Environment["ConnectionStrings__DefaultConnection"] = factory.ConnectionString;
            api.Environment["Jwt__SecretKey"] = factory.SigningKey;
            api.Environment["Jwt__Issuer"] = "FarmMonitoring.Tests";
            api.Environment["Jwt__Audience"] = "FarmMonitoring.Tests.Client";
            api.Environment["Monitoring__Enabled"] = api.Environment["MaintenanceScheduler__Enabled"] = "false";
            api.Environment["Logging__LogLevel__Default"] = "Warning";
            using var legacy = Process.Start(api)!;
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                await WaitReadyAsync(legacy, async () =>
                {
                    try
                    {
                        using var response = await http.GetAsync("http://127.0.0.1:5191");
                        return response.Headers.TryGetValues("X-SmartFarm-Test-Run", out var ids)
                            && ids.Single() == runner.Environment["SMARTFARM_TEST_RUN_ID"];
                    }
                    catch (HttpRequestException) { return false; }
                    catch (TaskCanceledException) { return false; }
                });
                var result = await RunStage("baseline");
                if (result != 0) return result;
            }
            finally { await StopAsync(legacy); }
        }
        finally { await StopAsync(mail); }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        startCurrent();
        foreach (var stage in new[] { "old-client", "current", "rollback" })
        {
            var result = await RunStage(stage);
            if (result != 0) return result;
        }
        return 0;
    }

    private static async Task WaitReadyAsync(Process process, Func<Task<bool>> ready)
    {
        for (var attempt = 0; attempt < 80 && !process.HasExited; attempt++)
        {
            if (await ready()) return;
            await Task.Delay(250);
        }
        throw new InvalidOperationException("The isolated baseline service did not become ready.");
    }

    private static async Task StopAsync(Process process)
    {
        if (!process.HasExited) process.Kill();
        await process.WaitForExitAsync();
    }
}

using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

internal sealed class Mf01ScheduleWorker(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<Mf01ScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        var step = new WorkerStep(scopes, logger, stoppingToken);
        try
        {
            do
            {
                await step.RunAsync("MF01 schedule warnings", services =>
                    services.GetRequiredService<Mf01ScheduleRepository>().NotifyAsync(stoppingToken));
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

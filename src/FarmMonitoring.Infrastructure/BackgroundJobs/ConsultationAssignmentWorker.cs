using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.Installations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

public sealed class ConsultationAssignmentWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ConsultationAssignmentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<IConsultationRepository>().ExpireAssignmentsAsync(stoppingToken);
                    await scope.ServiceProvider.GetRequiredService<ISiteVisitRepository>().MarkOverdueVisitsAsync(stoppingToken);
                    await scope.ServiceProvider.GetRequiredService<IInstallationJobRepository>().ExpireAssignmentsAsync(clock.GetUtcNow(), stoppingToken);
                    await scope.ServiceProvider.GetRequiredService<IServiceJobRepository>().ExpireInvitationsAsync(clock.GetUtcNow(), stoppingToken);
                    await scope.ServiceProvider.GetRequiredService<IInstallationFieldRepository>().WarnOverrunsAsync(clock.GetUtcNow(), stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Consultation maintenance failed; retrying next interval.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

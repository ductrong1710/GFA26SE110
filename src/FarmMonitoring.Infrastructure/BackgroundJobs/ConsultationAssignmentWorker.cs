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
        var step = new WorkerStep(scopes, logger, stoppingToken);
        try
        {
            do
            {
                await step.RunAsync("Consultation assignments", services =>
                    services.GetRequiredService<IConsultationRepository>().ExpireAssignmentsAsync(stoppingToken));
                await step.RunAsync("Overdue visits", services =>
                    services.GetRequiredService<ISiteVisitRepository>().MarkOverdueVisitsAsync(stoppingToken));
                await step.RunAsync("Installation assignments", services =>
                    services.GetRequiredService<IInstallationJobRepository>().ExpireAssignmentsAsync(clock.GetUtcNow(), stoppingToken));
                await step.RunAsync("Service invitations", services =>
                    services.GetRequiredService<IServiceJobRepository>().ExpireInvitationsAsync(clock.GetUtcNow(), stoppingToken));
                await step.RunAsync("Automatic installation supplements", services =>
                    services.GetRequiredService<IInstallationFieldRepository>().ProcessAutomaticSupplementsAsync(clock.GetUtcNow(), stoppingToken));
                await step.RunAsync("Installation overruns", services =>
                    services.GetRequiredService<IInstallationFieldRepository>().WarnOverrunsAsync(clock.GetUtcNow(), stoppingToken));
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

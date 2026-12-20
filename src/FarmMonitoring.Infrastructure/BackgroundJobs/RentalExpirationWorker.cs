using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

public sealed class RentalExpirationWorker(IServiceScopeFactory scopes, RentalExpirationSettings settings, ILogger<RentalExpirationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(settings.IntervalSeconds));
        var step = new WorkerStep(scopes, logger, stoppingToken);
        var deposits = new InterruptedCheckoutScan();
        var balances = new InterruptedCheckoutScan();
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await step.RunAsync("Rental expiration", services =>
                    services.GetRequiredService<RentalExpirationService>().RunOnceAsync(stoppingToken));
                await step.RunAsync("Rental renewals", services =>
                    services.GetRequiredService<RentalRenewalRepository>().ProcessDeadlinesAsync(stoppingToken));
                await step.RunAsync("Deposit recovery", services =>
                    services.GetRequiredService<ConsultationRepository>().RecoverRentalDepositsAsync(
                        services.GetRequiredService<PayOsService>(), services.GetRequiredService<IPayOsClient>(),
                        services.GetRequiredService<TimeProvider>().GetUtcNow(), deposits, stoppingToken));
                await step.RunAsync("Deposit deadlines", services =>
                    services.GetRequiredService<ConsultationRepository>().ProcessRentalDepositDeadlinesAsync(
                        services.GetRequiredService<IPayOsClient>(), services.GetRequiredService<TimeProvider>().GetUtcNow(), stoppingToken));
                await step.RunAsync("Balance deadlines", services =>
                    services.GetRequiredService<ElectronicRentalRepository>()
                        .ProcessDeadlinesAsync(services.GetRequiredService<IPayOsClient>(), balances, stoppingToken));
                await step.RunAsync("Zone expansion", services =>
                    services.GetRequiredService<ZoneExpansionRepository>().ExpireAsync(stoppingToken));
                await step.RunAsync("Crop conversion", services =>
                    services.GetRequiredService<CropConversionRepository>().ExpireAsync(stoppingToken));
                await step.RunAsync("Rental supplements", services =>
                    services.GetRequiredService<RentalSupplementRepository>()
                        .ProcessDeadlinesAsync(services.GetRequiredService<IPayOsClient>(), stoppingToken));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

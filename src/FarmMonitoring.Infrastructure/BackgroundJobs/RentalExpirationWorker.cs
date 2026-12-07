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
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<RentalExpirationService>().RunOnceAsync(stoppingToken);
                    await using var renewalScope = scopes.CreateAsyncScope();
                    await renewalScope.ServiceProvider.GetRequiredService<RentalRenewalRepository>().ProcessDeadlinesAsync(stoppingToken);
                    await using var depositScope = scopes.CreateAsyncScope();
                    var deposits = depositScope.ServiceProvider.GetRequiredService<ConsultationRepository>();
                    var provider = depositScope.ServiceProvider.GetRequiredService<IPayOsClient>();
                    var now = depositScope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
                    await deposits.RecoverRentalDepositsAsync(depositScope.ServiceProvider.GetRequiredService<PayOsService>(),
                        provider, now, stoppingToken);
                    await deposits.ProcessRentalDepositDeadlinesAsync(provider, now, stoppingToken);
                    await using var balanceScope = scopes.CreateAsyncScope();
                    await balanceScope.ServiceProvider.GetRequiredService<ElectronicRentalRepository>()
                        .ProcessDeadlinesAsync(balanceScope.ServiceProvider.GetRequiredService<IPayOsClient>(), stoppingToken);
                    await using var expansionScope = scopes.CreateAsyncScope();
                    await expansionScope.ServiceProvider.GetRequiredService<ZoneExpansionRepository>().ExpireAsync(stoppingToken);
                    await using var conversionScope = scopes.CreateAsyncScope();
                    await conversionScope.ServiceProvider.GetRequiredService<CropConversionRepository>().ExpireAsync(stoppingToken);
                    await using var supplementScope = scopes.CreateAsyncScope();
                    await supplementScope.ServiceProvider.GetRequiredService<RentalSupplementRepository>()
                        .ProcessDeadlinesAsync(supplementScope.ServiceProvider.GetRequiredService<IPayOsClient>(), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { logger.LogError(ex, "Rental expiration processing failed; retrying next interval."); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

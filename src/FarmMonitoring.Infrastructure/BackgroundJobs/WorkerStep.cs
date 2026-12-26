using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

internal sealed class WorkerStep(IServiceScopeFactory scopes, ILogger logger, CancellationToken stoppingToken)
{
    public async Task RunAsync(string name, Func<IServiceProvider, Task> run)
    {
        stoppingToken.ThrowIfCancellationRequested();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await run(scope.ServiceProvider);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Worker step {Step} failed and will retry next interval.", name);
        }
    }
}

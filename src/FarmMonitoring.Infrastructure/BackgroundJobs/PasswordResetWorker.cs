using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

internal static class PasswordResetMetrics
{
    private static readonly Meter Meter = new("FarmMonitoring.PasswordReset");
    internal static readonly Counter<long> QueueFull = Meter.CreateCounter<long>("password_reset.queue.full");
    internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("password_reset.processing.duration", "s");
}

public sealed class PasswordResetQueue(ILogger<PasswordResetQueue> logger) : IPasswordResetQueue
{
    // Queue only addresses, never reset tokens. Bounded memory; overload has a generic public response.
    private readonly Channel<string> requests = Channel.CreateBounded<string>(new BoundedChannelOptions(100)
        { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    public void Enqueue(string normalizedEmail)
    {
        if (requests.Writer.TryWrite(normalizedEmail)) return;
        PasswordResetMetrics.QueueFull.Add(1);
        logger.LogWarning("Password recovery queue is full; request was not queued.");
    }
    public IAsyncEnumerable<string> ReadAsync(CancellationToken ct) => requests.Reader.ReadAllAsync(ct);
}

public sealed class PasswordResetWorker(PasswordResetQueue queue, IServiceScopeFactory scopes,
    ILogger<PasswordResetWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in queue.ReadAsync(stoppingToken))
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<PasswordRecoveryService>().DeliverResetAsync(email, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception)
            {
                // Transport exceptions can contain addresses or message contents; never log them.
                logger.LogWarning("Password recovery delivery failed. Check SMTP configuration and availability.");
            }
            finally
            {
                PasswordResetMetrics.Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
            }
        }
    }
}

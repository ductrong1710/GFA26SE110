using System.Diagnostics.Metrics;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace FarmMonitoring.UnitTests;

public sealed class BackgroundJobTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Independent_steps_continue_in_order_in_fresh_scopes_after_failures(bool rental)
    {
        string[] expected = rental
            ? ["RentalExpirationService", "RentalRenewalRepository", "ConsultationRepository", "ConsultationRepository",
                "ElectronicRentalRepository", "ZoneExpansionRepository", "CropConversionRepository", "RentalSupplementRepository"]
            : ["IConsultationRepository", "ISiteVisitRepository", "IInstallationJobRepository",
                "IServiceJobRepository", "IInstallationFieldRepository", "IInstallationFieldRepository"];
        var scopes = new FailingScopes(expected[^1], expected.Length);
        using BackgroundService worker = rental
            ? new RentalExpirationWorker(scopes, new() { IntervalSeconds = 1 }, NullLogger<RentalExpirationWorker>.Instance)
            : new ConsultationAssignmentWorker(scopes, TimeProvider.System, NullLogger<ConsultationAssignmentWorker>.Instance);
        await worker.StartAsync(default);
        try { await scopes.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { await worker.StopAsync(default); }
        Assert.Equal(expected, scopes.Requests);
        Assert.Equal(expected.Length, scopes.Disposed);
        Assert.Equal(1, scopes.MaxActive);
    }

    [Fact]
    public async Task Password_reset_overflow_and_failed_processing_emit_metrics_without_personal_data()
    {
        using var listener = new MeterListener();
        long rejected = 0;
        var duration = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tagsSeen = false;
        listener.InstrumentPublished = (instrument, subscriber) =>
        {
            if (instrument.Meter.Name == "FarmMonitoring.PasswordReset") subscriber.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (instrument.Name != "password_reset.queue.full") return;
            tagsSeen |= !tags.IsEmpty;
            rejected += value;
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            if (instrument.Name != "password_reset.processing.duration") return;
            tagsSeen |= !tags.IsEmpty;
            duration.TrySetResult(value);
        });
        listener.Start();
        var queue = new PasswordResetQueue(NullLogger<PasswordResetQueue>.Instance);
        for (var i = 0; i <= 100; i++) queue.Enqueue("nobody@example.test");
        Assert.Equal(1, rejected);
        using var worker = new PasswordResetWorker(queue, new FailingScopes("PasswordRecoveryService"),
            NullLogger<PasswordResetWorker>.Instance);
        await worker.StartAsync(default);
        try { Assert.True(await duration.Task.WaitAsync(TimeSpan.FromSeconds(5)) >= 0); }
        finally { await worker.StopAsync(default); }
        Assert.False(tagsSeen);
    }

    private sealed class FailingScopes(string last, int minRequests = 1) : IServiceScopeFactory
    {
        public List<string> Requests { get; } = [];
        public int Disposed { get; private set; }
        public int MaxActive { get; private set; }
        private int active;
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IServiceScope CreateScope()
        {
            MaxActive = Math.Max(MaxActive, ++active);
            return new Scope(this);
        }

        private sealed class Scope(FailingScopes owner) : IServiceScope, IServiceProvider
        {
            public IServiceProvider ServiceProvider => this;

            public object? GetService(Type serviceType)
            {
                owner.Requests.Add(serviceType.Name);
                throw new InvalidOperationException("Simulated resolution failure");
            }

            public void Dispose()
            {
                owner.active--;
                owner.Disposed++;
                if (owner.Requests.Count >= owner.MinRequests && owner.Requests.LastOrDefault() == owner.LastService) owner.Finished.TrySetResult();
            }
        }

        private string LastService => last;
        private int MinRequests => minRequests;
    }
}

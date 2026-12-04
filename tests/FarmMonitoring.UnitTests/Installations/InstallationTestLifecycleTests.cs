using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public sealed class InstallationTestLifecycleTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch;

    [Fact]
    public void PreparationDoesNotRecordAFlightOrAllowSyncBeforeAFlightEnds()
    {
        var attempt = new InstallationTestLifecycle();
        var request = Guid.NewGuid();
        Assert.Null(attempt.FlightStartedAt);
        Assert.False(attempt.RecordFlightEnd(request, At));
        Assert.True(attempt.RecordFlightStart(At));
        Assert.False(attempt.RecordVerifiedSyncOutcome(request, true, At));
        Assert.True(attempt.RecordFlightEnd(request, At));
        Assert.Equal(0, Assert.Single(attempt.Requests).Number);
        Assert.Equal(0, attempt.RetriesUsed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SuccessfulRetryClosesSynchronizationWithoutCreatingAnotherFlight(int successfulRetry)
    {
        var attempt = FailedAutomaticSync();
        for (var retry = 1; retry <= successfulRetry; retry++)
        {
            var id = Guid.NewGuid();
            var request = Assert.IsType<InstallationTestSyncRequest>(attempt.RequestRetry(id, At));
            Assert.Equal(retry, request.Number);
            Assert.Equal(request, attempt.RequestRetry(id, At));
            Assert.Null(attempt.RequestRetry(Guid.NewGuid(), At));
            Complete(attempt, id, retry == successfulRetry);
        }
        Assert.Equal(InstallationTestState.Synchronized, attempt.State);
        Assert.Equal(successfulRetry, attempt.RetriesUsed);
        Assert.Equal(At, attempt.FlightStartedAt);
        Assert.Null(attempt.RequestRetry(Guid.NewGuid(), At));
    }

    [Fact]
    public void ThirdFailureIsTerminalAndLateSuccessCannotReopenIt()
    {
        var attempt = FailedAutomaticSync();
        var id = Guid.Empty;
        for (var retry = 1; retry <= 3; retry++)
        {
            id = Guid.NewGuid();
            Assert.NotNull(attempt.RequestRetry(id, At));
            Complete(attempt, id, false);
        }
        Assert.Equal(InstallationTestState.SyncFailed, attempt.State);
        Assert.False(attempt.RecordVerifiedSyncOutcome(id, true, At));
        Assert.Null(attempt.RequestRetry(Guid.NewGuid(), At));
        Assert.Equal(4, attempt.Requests.Count);
    }

    private static InstallationTestLifecycle FailedAutomaticSync()
    {
        var attempt = new InstallationTestLifecycle();
        var id = Guid.NewGuid();
        Assert.True(attempt.RecordFlightStart(At));
        Assert.True(attempt.RecordFlightEnd(id, At));
        Complete(attempt, id, false);
        return attempt;
    }

    [Fact]
    public void StartsDeadlineOnlyWhenDeviceAcknowledgesAndPreservesItAfterRestore()
    {
        var attempt = new InstallationTestLifecycle();
        var id = Guid.NewGuid();
        Assert.True(attempt.RecordFlightStart(At));
        Assert.True(attempt.RecordFlightEnd(id, At));
        var started = At.AddMinutes(5);
        Assert.False(attempt.ExpireSync(started));
        Assert.Null(Assert.Single(attempt.Requests).DeadlineAt);
        Assert.True(attempt.BeginSync(id, started));
        var restored = InstallationTestLifecycle.Restore(attempt.State, attempt.FlightStartedAt, attempt.FlightEndedAt, attempt.Requests);
        Assert.True(restored.BeginSync(id, started.AddSeconds(10)));
        Assert.Equal(started.AddSeconds(120), Assert.Single(restored.Requests).DeadlineAt);
        Assert.False(restored.RecordVerifiedSyncOutcome(id, true, started.AddSeconds(120)));
        Assert.True(restored.ExpireSync(started.AddSeconds(120)));
        Assert.Equal(InstallationTestState.RetryAvailable, restored.State);
    }

    private static void Complete(InstallationTestLifecycle attempt, Guid id, bool succeeded)
    {
        Assert.True(attempt.BeginSync(id, At));
        Assert.False(attempt.RecordVerifiedSyncOutcome(Guid.NewGuid(), succeeded, At));
        Assert.True(attempt.RecordVerifiedSyncOutcome(id, succeeded, At));
        Assert.True(attempt.RecordVerifiedSyncOutcome(id, succeeded, At));
    }
}

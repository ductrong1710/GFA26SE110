namespace FarmMonitoring.Domain.Entities;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<InstallationTestState>))]
public enum InstallationTestState { Prepared, Flying, Syncing, RetryAvailable, Synchronized, SyncFailed, Simulated }
public enum InstallationTestSyncState { Pending, Processing, Succeeded, Failed }

public sealed class InstallationTestLifecycle
{
    public const int MaxRetries = 3;
    public static readonly TimeSpan DefaultSyncTimeout = TimeSpan.FromSeconds(120);
    private readonly List<InstallationTestSyncRequest> requests = [];

    public InstallationTestState State { get; private set; } = InstallationTestState.Prepared;
    public DateTimeOffset? FlightStartedAt { get; private set; }
    public DateTimeOffset? FlightEndedAt { get; private set; }
    public IReadOnlyList<InstallationTestSyncRequest> Requests => requests.AsReadOnly();
    public int RetriesUsed => Math.Max(0, requests.Count - 1);

    public static InstallationTestLifecycle Restore(InstallationTestState state, DateTimeOffset? flightStartedAt,
        DateTimeOffset? flightEndedAt, IEnumerable<InstallationTestSyncRequest> savedRequests)
    {
        var lifecycle = new InstallationTestLifecycle
        {
            State = state, FlightStartedAt = flightStartedAt, FlightEndedAt = flightEndedAt
        };
        lifecycle.requests.AddRange(savedRequests.OrderBy(request => request.Number));
        return lifecycle;
    }

    public bool RecordFlightStart(DateTimeOffset at)
    {
        if (State != InstallationTestState.Prepared) return false;
        FlightStartedAt = at;
        State = InstallationTestState.Flying;
        return true;
    }

    public bool RecordFlightEnd(Guid executionRequestId, DateTimeOffset at, DateTimeOffset? receivedAt = null)
    {
        if (State != InstallationTestState.Flying || executionRequestId == Guid.Empty || at < FlightStartedAt || receivedAt < at)
            return false;
        FlightEndedAt = at;
        AddRequest(executionRequestId, receivedAt ?? at);
        return true;
    }

    public InstallationTestSyncRequest? RequestRetry(Guid requestId, DateTimeOffset at)
    {
        if (requestId == Guid.Empty) return null;
        var existing = requests.FirstOrDefault(request => request.Id == requestId);
        if (existing is not null) return existing.Number > 0 ? existing : null;
        return State == InstallationTestState.RetryAvailable && RetriesUsed < MaxRetries &&
            requests[^1].CompletedAt is { } previousCompletion && at >= previousCompletion
            ? AddRequest(requestId, at) : null;
    }

    public bool BeginSync(Guid requestId, DateTimeOffset at, TimeSpan? timeout = null)
    {
        var duration = timeout ?? DefaultSyncTimeout;
        if (State != InstallationTestState.Syncing || duration <= TimeSpan.Zero ||
            requests[^1] is not { } request || request.Id != requestId || at < request.RequestedAt) return false;
        if (request.State == InstallationTestSyncState.Processing) return true;
        if (request.State != InstallationTestSyncState.Pending) return false;
        requests[^1] = request with { State = InstallationTestSyncState.Processing, StartedAt = at, DeadlineAt = at.Add(duration) };
        return true;
    }

    public bool ExpireSync(DateTimeOffset now)
    {
        if (State != InstallationTestState.Syncing || requests[^1].DeadlineAt is not { } deadline || now < deadline)
            return false;
        return RecordVerifiedSyncOutcome(requests[^1].Id, false, deadline);
    }

    // Only a device outcome validated against the execution and ingestion receipts may reach this transition.
    public bool RecordVerifiedSyncOutcome(Guid requestId, bool succeeded, DateTimeOffset at)
    {
        var requestedState = succeeded ? InstallationTestSyncState.Succeeded : InstallationTestSyncState.Failed;
        var previous = requests.FirstOrDefault(request => request.Id == requestId);
        if (previous?.CompletedAt is not null) return previous.State == requestedState;
        if (State != InstallationTestState.Syncing || requests[^1] is not { State: InstallationTestSyncState.Processing } request ||
            request.Id != requestId || at < request.StartedAt) return false;
        if (succeeded && at >= request.DeadlineAt) return false;
        requests[^1] = request with { State = requestedState, CompletedAt = at };
        State = succeeded ? InstallationTestState.Synchronized :
            RetriesUsed >= MaxRetries ? InstallationTestState.SyncFailed : InstallationTestState.RetryAvailable;
        return true;
    }

    private InstallationTestSyncRequest AddRequest(Guid id, DateTimeOffset at)
    {
        var request = new InstallationTestSyncRequest(id, requests.Count, at, InstallationTestSyncState.Pending);
        requests.Add(request);
        State = InstallationTestState.Syncing;
        return request;
    }
}

public sealed record InstallationTestSyncRequest(Guid Id, int Number, DateTimeOffset RequestedAt,
    InstallationTestSyncState State, DateTimeOffset? StartedAt = null, DateTimeOffset? CompletedAt = null,
    DateTimeOffset? DeadlineAt = null);

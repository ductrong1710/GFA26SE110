namespace FarmMonitoring.Domain.Entities;

public static class InstallationGroundTestLifecycle
{
    public static bool Active(GroundTestState state) =>
        state is GroundTestState.PREPARED or GroundTestState.RUNNING or GroundTestState.SYNCING;

    public static bool Close(InstallationGroundTestSession session, GroundTestState state, DateTimeOffset now, string reason)
    {
        if (!Active(session.State) || state is not (GroundTestState.CANCELLED or GroundTestState.FAILED
            or GroundTestState.EXPIRED or GroundTestState.INVALIDATED)) return false;
        session.State = state;
        session.Reason = reason;
        session.ClosedAt = now;
        return true;
    }

    public static bool FinishEvaluation(InstallationGroundTestSession session, bool allPassed, DateTimeOffset now)
    {
        if (session.State != GroundTestState.SYNCING || session.StartedAt is not { } start ||
            session.CollectionEndedAt is not { } end || session.SealedAt is not { } seal ||
            start < session.CreatedAt || end < start || seal < end || seal >= session.ExpiresAt || now < seal)
            return false;
        session.State = allPassed ? GroundTestState.VERIFIED : GroundTestState.FAILED;
        session.Reason = allPassed ? null : "SENSOR_TEST_FAILED";
        session.ClosedAt = now;
        return true;
    }

    public static bool Apply(InstallationGroundTestSession session, string action, DateTimeOffset now, string? failureCode = null)
    {
        if (!Active(session.State) || now < session.CreatedAt || session.SealedAt.HasValue) return false;
        if (now >= session.ExpiresAt)
        {
            Close(session, GroundTestState.EXPIRED, now, "SESSION_EXPIRED");
            return false;
        }
        switch (action, session.State)
        {
            case ("start", GroundTestState.PREPARED):
                session.StartedAt = now;
                session.State = GroundTestState.RUNNING;
                return true;
            case ("records", GroundTestState.RUNNING):
                return true;
            case ("end-collection", GroundTestState.RUNNING):
                session.CollectionEndedAt = now;
                session.State = GroundTestState.SYNCING;
                return true;
            case ("complete", GroundTestState.SYNCING):
                // Sealing alone does not establish a sensor result.
                session.SealedAt = now;
                return true;
            case ("failure", _):
                return Close(session, GroundTestState.FAILED, now, failureCode ?? "DEVICE_FAILURE");
            default:
                return false;
        }
    }
}

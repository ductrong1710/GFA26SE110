using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Sync;

public sealed record GatewayTimeAnchorRequest(Guid BootSessionId);
public sealed record GatewayTimeAnchorResponse(string AnchorToken, Guid AnchorId, int GatewayId,
    Guid BootSessionId, DateTimeOffset ServerReceivedAt, DateTimeOffset ServerSentAt, DateTimeOffset ExpiresAt);
public sealed record OfflineGrantRequest(int MissionId, string TimeAnchorToken);
public sealed record OfflineChannelScope(int SensorGatewayId, int SensorNodeId, string SensorNodeCode,
    int SensorChannelId, string ChannelCode, int FarmId, int ZoneId, int RegistrationId,
    DateTimeOffset RegisteredAt, DateTimeOffset? RegistrationRevokedAt,
    DateTimeOffset ValidFrom, DateTimeOffset ValidUntil,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SensorInstanceCode = null);
public sealed record OfflineEntitlementSnapshot(int SensorChannelId, int FarmId, int ZoneId, int OwnerId,
    string Source, int? ContractId, int? SetupId, int? SerialId,
    DateTimeOffset ValidFrom, DateTimeOffset ValidUntil, string? SensorSerial = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SensorInstanceCode = null);
public sealed record OfflineSerialInstallation(DateTimeOffset? ReleasedAt);
public sealed record OfflineScopeRevocation(int RegistrationId, DateTimeOffset RevokedAt);
public sealed record OfflineGrantResponse(string GrantToken, string ProofKey, Guid GrantId, int GatewayId,
    int MissionId, int FarmId, Guid BootSessionId, Guid TimeAnchorId, DateTimeOffset AnchorServerReceivedAt,
    DateTimeOffset AnchorServerSentAt, DateTimeOffset AnchorUtc,
    DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, int PlanRevision, string LaunchSession,
    IReadOnlyList<OfflineChannelScope> Channels, DateTimeOffset? RevokedAt = null,
    IReadOnlyList<OfflineScopeRevocation>? ScopeRevocations = null, bool CollectionAllowed = true);
public sealed record OfflineCollectionEvidence(Guid BootSessionId, Guid TimeAnchorId, string GrantToken, long ElapsedMilliseconds,
    int ObservedRoundTripMilliseconds, string Proof);
public sealed record OfflineProofInput(Guid GrantId, int GatewayId, int MissionId, Guid BootSessionId,
    long ElapsedMilliseconds, int ObservedRoundTripMilliseconds, string SensorNodeCode,
    string ChannelCode, string SourceRecordKey, decimal Value, DateTimeOffset MeasuredAt);
public sealed record OfflineGrantClaims(Guid GrantId, int GatewayId, int MissionId, int FarmId,
    Guid BootSessionId, Guid TimeAnchorId, DateTimeOffset AnchorServerReceivedAt,
    DateTimeOffset AnchorServerSentAt, DateTimeOffset AnchorUtc, DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt, int PlanRevision, string LaunchSession, string ScopeHash, string KeyNonce);
public sealed record OfflineTimeAnchorClaims(Guid AnchorId, int GatewayId, Guid BootSessionId,
    DateTimeOffset ServerReceivedAt, DateTimeOffset ServerSentAt, DateTimeOffset ExpiresAt);
public sealed record OfflineEvidenceDecision(bool Allowed, string ReasonCode,
    DateTimeOffset? CollectedAt = null, string? ProofHash = null, Guid? GrantId = null,
    int? TimeUncertaintyMilliseconds = null, OfflineEntitlementSnapshot? Entitlement = null, DateTimeOffset? ReviewRemovalAt = null);

public interface IOfflineCollectionRepository
{
    Task<OfflineCollectionGrant?> FindAsync(Guid id, CancellationToken ct);
    Task<OfflineCollectionGrant?> FindForSessionAsync(int gatewayId, int missionId, Guid bootSessionId,
        Guid timeAnchorId, CancellationToken ct);
    Task AddAsync(OfflineCollectionGrant grant, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    Task<bool> IsGatewayActiveUavAsync(int gatewayId, CancellationToken ct);
    Task<OfflineSerialInstallation?> FindSerialInstallationAsync(int setupId, int serialId, CancellationToken ct);
    Task<bool> IsRegistrationValidAtAsync(int registrationId, int gatewayId, int sensorGatewayId,
        int sensorNodeId, DateTimeOffset at, DateTimeOffset? removalUnderReview, CancellationToken ct);
}

public interface IOfflineSyncCryptography
{
    string SignTimeAnchor(OfflineTimeAnchorClaims claims);
    bool TryReadTimeAnchor(string token, out OfflineTimeAnchorClaims claims);
    string SignGrant(OfflineGrantClaims claims);
    bool TryReadGrant(string token, out OfflineGrantClaims claims);
    string DeriveProofKey(Guid grantId, string keyNonce);
    string SignProof(string proofKey, OfflineProofInput input);
    bool VerifyProof(string proofKey, OfflineProofInput input, string proof);
}

public sealed record OfflineEvidenceContext(int GatewayId, int MissionId, int SensorChannelId,
    int SensorNodeId, string SensorNodeCode, string ChannelCode, int ZoneId, int FarmId,
    int? SensorGatewayId, decimal Value, DateTimeOffset MeasuredAt, DateTimeOffset SubmittedCollectedAt,
    string SourceRecordKey, OfflineCollectionEvidence Evidence);


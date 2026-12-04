namespace FarmMonitoring.Domain.Entities;

/// <summary>Immutable, short-lived permission snapshot for one offline Mission boot session.</summary>
public sealed class OfflineCollectionGrant
{
    public Guid Id { get; set; }
    public int GatewayId { get; set; }
    public Gateway Gateway { get; set; } = null!;
    public int MissionId { get; set; }
    public Mission Mission { get; set; } = null!;
    public int FarmId { get; set; }
    public Guid BootSessionId { get; set; }
    public Guid TimeAnchorId { get; set; }
    public DateTimeOffset AnchorServerReceivedAt { get; set; }
    public DateTimeOffset AnchorServerSentAt { get; set; }
    public DateTimeOffset AnchorUtc { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int PlanRevision { get; set; }
    public string LaunchSession { get; set; } = "";
    public string ScopeJson { get; set; } = "[]";
    public string EntitlementSnapshotJson { get; set; } = "[]";
    public string ScopeRevocationsJson { get; set; } = "[]";
    public string KeyNonce { get; set; } = "";
    public DateTimeOffset? RevokedAt { get; set; }
}

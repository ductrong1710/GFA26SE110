namespace FarmMonitoring.Domain.Entities;

public enum ServicePlanStatus { PROPOSED, APPROVED, REJECTED, EXECUTED, APPLIED, AWAITING_OWNER, SUPERSEDED }
public sealed class ServicePlan
{
    public int Id { get; set; }
    public int Version { get; set; } = 1;
    public string HandlingType { get; set; } = "REPAIR";
    public string WarrantyEvidenceJson { get; set; } = "[]";
    public string ContractSnapshotJson { get; set; } = "{}";
    public int? OwnerApprovedById { get; set; }
    public DateTimeOffset? OwnerApprovedAt { get; set; }
    public DateTimeOffset? ExecutedAt { get; set; }
    public int? SupersedesId { get; set; }
    public int JobId { get; set; }
    public ServiceJob Job { get; set; } = null!;
    public int OldAssignmentId { get; set; }
    public int? SensorNodeId { get; set; }
    public int? UavId { get; set; }
    public int? GatewayId { get; set; }
    public int TechnicianId { get; set; }
    public int? ReviewerId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string Note { get; set; } = "";
    public string? ReviewNote { get; set; }
    public ServicePlanStatus Status { get; set; }
    public string PriceLinesJson { get; set; } = "[]";
    public decimal TotalVnd { get; set; }
    public string EvidenceJson { get; set; } = "{}";
}

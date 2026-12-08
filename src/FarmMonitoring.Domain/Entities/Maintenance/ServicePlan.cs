namespace FarmMonitoring.Domain.Entities;

public enum ServicePlanStatus { PROPOSED, APPROVED, REJECTED, EXECUTED, APPLIED, SUPERSEDED }
public sealed class ServicePlan
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public ServiceJob Job { get; set; } = null!;
    public int? MaterialSerialId { get; set; }
    public ServiceMaterialSerial? MaterialSerial { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public string? RemovalNote { get; set; }
    public string? SpareCode { get; set; }
    public DateTimeOffset? InstalledAt { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public string? FieldVerification { get; set; }
    public int? VerifiedById { get; set; }
    public int? OldAssignmentId { get; set; }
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
    public bool? OwnerApproved { get; set; }
    public int? OwnerDecisionById { get; set; }
    public DateTimeOffset? OwnerDecisionAt { get; set; }
    public string? OwnerDecisionNote { get; set; }
    public decimal TotalVnd { get; set; }
    public string EvidenceJson { get; set; } = "{}";
}

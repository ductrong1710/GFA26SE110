namespace FarmMonitoring.Domain.Entities;

public enum ServiceSupplyStatus { REQUESTED, APPROVED, RECEIVED, CONSUMED, REJECTED, CANCELLED, RETURNED }
public sealed class ServiceSupplyRequest
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int PlanId { get; set; }
    public int TechnicianId { get; set; }
    public ServiceSupplyStatus Status { get; set; }
    public int Revision { get; set; } = 1;
    public string Note { get; set; } = "";
    public string? ReviewNote { get; set; }
    public int? ReviewedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public DateTimeOffset? ReceivedAt { get; set; }
    public DateTimeOffset? ReturnedAt { get; set; }
    public List<ServiceSupplyLine> Lines { get; set; } = [];
}
public sealed class ServiceSupplyLine
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int PlanLineNumber { get; set; }
    public string Name { get; set; } = "";
    public int Requested { get; set; }
    public int Approved { get; set; }
    public int Received { get; set; }
    public int Used { get; set; }
}

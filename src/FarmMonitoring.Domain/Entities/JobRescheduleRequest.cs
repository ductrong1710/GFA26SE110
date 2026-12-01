namespace FarmMonitoring.Domain.Entities;
public enum JobRescheduleStatus { PENDING, APPROVED, REJECTED }
public sealed class JobRescheduleRequest
{
    public int Id { get; set; }
    public int? ServiceJobId { get; set; }
    public int? InstallationJobId { get; set; }
    public int TechnicianId { get; set; }
    public int Revision { get; set; } = 1;
    public int? OriginalJobRevision { get; set; }
    public JobRescheduleStatus Status { get; set; }
    public string Reason { get; set; } = "";
    public string EvidenceJson { get; set; } = "[]";
    public DateTimeOffset EarliestAt { get; set; }
    public DateTimeOffset OldScheduledAt { get; set; }
    public DateTimeOffset OldScheduledEndAt { get; set; }
    public DateTimeOffset? OldDepartureAt { get; set; }
    public DateTimeOffset? OldReturnAt { get; set; }
    public DateTimeOffset? ScheduledAt { get; set; }
    public DateTimeOffset? ScheduledEndAt { get; set; }
    public DateTimeOffset? DepartureAt { get; set; }
    public DateTimeOffset? ReturnAt { get; set; }
    public int? ReviewedById { get; set; }
    public string? ReviewNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

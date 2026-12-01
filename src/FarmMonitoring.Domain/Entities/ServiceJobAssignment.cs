namespace FarmMonitoring.Domain.Entities;

public enum ServiceAssignmentDecision { PENDING, ACCEPTED, REJECTED, SUPERSEDED, LEGACY }
public sealed class ServiceJobAssignment
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int Sequence { get; set; }
    public int TechnicianId { get; set; }
    public bool IsCurrent { get; set; }
    public ServiceAssignmentDecision Decision { get; set; }
    public int? AssignedById { get; set; }
    public bool IsLegacyImport { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset ScheduledAt { get; set; }
    public DateTimeOffset ScheduledEndAt { get; set; }
    public DateTimeOffset? DepartureAt { get; set; }
    public DateTimeOffset? ReturnAt { get; set; }
}

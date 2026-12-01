namespace FarmMonitoring.Domain.Entities;

public enum ServiceJobStatus { ASSIGNED, UNASSIGNED, ACCEPTED, IN_PROGRESS, REPORT_SUBMITTED, OWNER_CONFIRMED, REWORK, CLOSED }
public enum ServiceJobType { MAINTENANCE, REPAIR }
public enum ServiceJobAction { ASSIGNED, REASSIGNED, STARTED, REPORT_SUBMITTED, OWNER_CONFIRMED, RETURNED, CLOSED, DEVICE_REPLACED, PLAN_PROPOSED, PLAN_APPROVED, PLAN_REJECTED, PLAN_EXECUTED, REOPENED, ACCEPTED, DECLINED, OWNER_QUOTE_APPROVED, OWNER_QUOTE_REJECTED, SUPPLY_REQUESTED, SUPPLY_APPROVED, SUPPLY_REJECTED, SUPPLY_RECEIVED, SUPPLY_RETURNED, RESCHEDULE_REQUESTED, RESCHEDULE_APPROVED, RESCHEDULE_REJECTED, MAINTENANCE_GENERATED, CREATED }
public sealed class ServiceJob
{
    public int Id { get; set; }
    public int? IncidentId { get; set; }
    public DeviceIncident? Incident { get; set; }
    public int RentalDeviceAssignmentId { get; set; }
    public RentalDeviceAssignment RentalDeviceAssignment { get; set; } = null!;
    public ServiceJobType Type { get; set; }
    public int? TechnicianId { get; set; }
    public DateTimeOffset? ScheduledAt { get; set; }
    public DateTimeOffset? ScheduledEndAt { get; set; }
    public ServiceJobStatus Status { get; set; }
    public ServiceJobStatus? ResumeStatus { get; set; }
    public DateTimeOffset? DepartureAt { get; set; }
    public DateTimeOffset? ReturnAt { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public List<ServiceJobHistory> History { get; set; } = [];
    public List<ServiceDeviceReplacement> Replacements { get; set; } = [];
}
public sealed class ServiceJobHistory
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public ServiceJob Job { get; set; } = null!;
    public ServiceJobAction Action { get; set; }
    public int UserId { get; set; }
    public int? TechnicianId { get; set; }
    public DateTimeOffset? ScheduledAt { get; set; }
    public DateTimeOffset? ScheduledEndAt { get; set; }
    public DateTimeOffset? DepartureAt { get; set; }
    public DateTimeOffset? ReturnAt { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

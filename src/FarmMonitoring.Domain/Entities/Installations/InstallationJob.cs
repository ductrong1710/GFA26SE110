namespace FarmMonitoring.Domain.Entities;

public enum InstallationJobStatus { ASSIGNED, IN_PROGRESS, REPORT_SUBMITTED, OWNER_CONFIRMED, APPROVED, REWORK, PENDING_ACCEPTANCE, ACCEPTED, DECLINED, ACCEPTANCE_EXPIRED, STOCK_REVIEW, READY_TO_TRAVEL, AWAITING_DEVICE_RECEIPT, TRAVELING, AT_FARM, WAITING_SUPPLEMENT, AWAITING_CUSTOMER_ACCEPTANCE, AWAITING_ACCEPTANCE_RESOLUTION, AWAITING_CONTRACT_CONFIRMATION, AWAITING_RENTAL_BALANCE }
public enum InstallationJobAction { ASSIGNED, REASSIGNED, STARTED, REPORT_SUBMITTED, OWNER_CONFIRMED, APPROVED, RETURNED, DEVICES_ALLOCATED, ACCEPTED, DECLINED, ACCEPTANCE_EXPIRED, STOCK_SUBMITTED, STOCK_RETURNED, STOCK_ISSUED, DEVICES_RECEIVED }

public static class InstallationJobStatusExtensions
{
    // B08.2 stored this status only after stock had already been issued.
    public static InstallationJobStatus CurrentStatus(this InstallationJobStatus status) =>
        status == InstallationJobStatus.AWAITING_DEVICE_RECEIPT ? InstallationJobStatus.READY_TO_TRAVEL : status;
}
public sealed class InstallationJob
{
    public int Id { get; set; }
    public int InstallationRequestId { get; set; }
    public InstallationRequest InstallationRequest { get; set; } = null!;
    public int TechnicianId { get; set; }
    public DateTimeOffset ScheduledAt { get; set; }
    public DateTimeOffset ScheduledEndAt { get; set; }
    public DateTimeOffset? AcceptanceDeadlineAt { get; set; }
    public DateTimeOffset? TripStartAt { get; set; }
    public DateTimeOffset? TripEndAt { get; set; }
    public string? TripPlanJson { get; set; }
    public InstallationJobStatus Status { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public List<InstallationJobHistory> History { get; set; } = [];
}
public sealed class InstallationJobHistory
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public InstallationJob Job { get; set; } = null!;
    public InstallationJobAction Action { get; set; }
    public int UserId { get; set; }
    public int TechnicianId { get; set; }
    public DateTimeOffset ScheduledAt { get; set; }
    public DateTimeOffset ScheduledEndAt { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

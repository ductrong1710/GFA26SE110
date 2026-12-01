namespace FarmMonitoring.Domain.Entities;
public sealed class MaintenanceScheduleHistory
{
    public int Id { get; set; }
    public int ScheduleId { get; set; }
    public int UserId { get; set; }
    public string Action { get; set; } = "";
    public string SnapshotJson { get; set; } = "{}";
    public string? PreviousSnapshotJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

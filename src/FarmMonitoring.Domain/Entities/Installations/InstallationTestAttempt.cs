namespace FarmMonitoring.Domain.Entities;

public sealed class InstallationTestAttempt
{
    public int Id { get; set; }
    public int? ServicePlanId { get; set; }
    public ServicePlan? ServicePlan { get; set; }
    public int? InstallationJobId { get; set; }
    public int FarmId { get; set; }
    public int TechnicianId { get; set; }
    public int Number { get; set; }
    public Guid ExecutionId { get; set; }
    public DateTimeOffset PreparedAt { get; set; }
    public DateTimeOffset? FlightStartedAt { get; set; }
    public DateTimeOffset? FlightEndedAt { get; set; }
    public InstallationTestState State { get; set; }
    public DateTimeOffset? SyncDeadlineAt { get; set; }
    public string SnapshotJson { get; set; } = "";
    public string SyncHistoryJson { get; set; } = "[]";
    public string? ResultsJson { get; set; }
    public uint Version { get; set; }
}

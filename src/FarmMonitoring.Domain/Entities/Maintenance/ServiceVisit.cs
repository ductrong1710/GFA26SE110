namespace FarmMonitoring.Domain.Entities;

public sealed class ServiceVisit
{
    public int JobId { get; set; }
    public int Number { get; set; }
    public int TechnicianId { get; set; }
    public DateTimeOffset? DepartureAt { get; set; }
    public DateTimeOffset ScheduledAt { get; set; }
    public DateTimeOffset ScheduledEndAt { get; set; }
    public DateTimeOffset? StoppedAt { get; set; }
    public string CompletedWork { get; set; } = "";
    public string RemainingWork { get; set; } = "";
    public string StopReason { get; set; } = "";
    public string MaterialsNeeded { get; set; } = "";
    public DateTimeOffset? ProposedAt { get; set; }
    public DateTimeOffset? ReturnedAt { get; set; }
    public List<ServiceVisitNeed> Needs { get; set; } = [];
    public List<ServiceVisitItem> Items { get; set; } = [];
}

public sealed class ServiceVisitNeed
{
    public int JobId { get; set; }
    public int VisitNumber { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
}

public sealed class ServiceVisitItem
{
    public int JobId { get; set; }
    public int VisitNumber { get; set; }
    public int DeviceId { get; set; }
    public int? IssueMovementId { get; set; }
    public int? ReceiptMovementId { get; set; }
    public string? ReceiptEvidence { get; set; }
    public string Disposition { get; set; } = "";
    public string Note { get; set; } = "";
}

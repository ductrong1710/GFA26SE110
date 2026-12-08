namespace FarmMonitoring.Domain.Entities;

public enum ServiceMaterialStatus { QuantityPending, QuantityReturned, QuantityApproved, IssuePending, IssueReturned, Issued, Cancelled }
public enum ServiceMaterialReviewStage { Quantity, Issue }
public enum ServiceMaterialDispositionKind { ManualCancellation, JobClosedCancellation, ReconciliationRequired, VisitEndedCancellation }

public sealed class ServiceMaterialDisposition
{
    public int RequestId { get; set; }
    public ServiceMaterialDispositionKind Kind { get; set; }
    public int ActorId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class ServiceMaterialRequest
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int VisitNumber { get; set; } = 1;
    public string ClientRequestId { get; set; } = "";
    public int Revision { get; set; } = 1;
    public ServiceMaterialStatus Status { get; set; }
}

public sealed class ServiceMaterialVersion
{
    public int RequestId { get; set; }
    public int Version { get; set; }
    public int SubmittedById { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class ServiceMaterialLine
{
    public int RequestId { get; set; }
    public int Version { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
}

public sealed class ServiceMaterialDecision
{
    public int RequestId { get; set; }
    public int Version { get; set; }
    public ServiceMaterialReviewStage Stage { get; set; }
    public bool Approved { get; set; }
    public string Note { get; set; } = "";
    public int ReviewedById { get; set; }
    public DateTimeOffset ReviewedAt { get; set; }
}

public sealed class ServiceMaterialSerial
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int Version { get; set; }
    public int ProductId { get; set; }
    public int InventoryDeviceId { get; set; }
    public int SelectedById { get; set; }
    public DateTimeOffset SelectedAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}

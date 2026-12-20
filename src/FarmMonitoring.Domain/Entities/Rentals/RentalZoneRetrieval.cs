namespace FarmMonitoring.Domain.Entities;

public enum RentalRetrievalStatus { Scheduled, OnSite, Reported, RevisionRequested, Approved, Completed, Incomplete, Cancelled }
public enum RentalRetrievalOutcome { Pending, Removed, Damaged, Missing, Unable }
public enum RentalRetrievalInspection { Available, WaitingRepair }

public sealed class RentalZoneRetrieval
{
    public int Id { get; set; }
    public int RentalId { get; set; }
    public int FarmId { get; set; }
    public int OwnerId { get; set; }
    public int CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset AppointmentAt { get; set; }
    public DateTimeOffset TripStartAt { get; set; }
    public DateTimeOffset TripEndAt { get; set; }
    public RentalRetrievalStatus Status { get; set; }
    public int Revision { get; set; } = 1;
    public string? FollowUp { get; set; }
    public int? ActiveTripId { get; set; }
    public InstallationTrip Trip { get; set; } = null!;
    public List<RentalRetrievalItem> Items { get; set; } = [];
    public List<RentalRetrievalEvent> History { get; set; } = [];

    public bool InFieldWindow(DateTimeOffset now, bool departing) =>
        now >= (departing ? TripStartAt : AppointmentAt) && now < TripEndAt;
}

public sealed class RentalRetrievalItem
{
    public int Id { get; set; }
    public int RetrievalId { get; set; }
    public int SetupId { get; set; }
    public InstallationDeviceSetup Setup { get; set; } = null!;
    public int? ZoneId { get; set; }
    public bool Open { get; set; } = true;
    public RentalRetrievalOutcome Outcome { get; set; }
    public string? Note { get; set; }
    public string? ImagesJson { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public DateTimeOffset? ReceivedAt { get; set; }
    public RentalRetrievalInspection? Inspection { get; set; }
    public DateTimeOffset? InspectedAt { get; set; }
    public DateTimeOffset? RedeploymentApprovedAt { get; set; }
    public int? StockMovementId { get; set; }
    public StockMovement? StockMovement { get; set; }

    public bool CanInspect(RentalRetrievalInspection condition) =>
        RemovedAt != null && ReceivedAt != null && InspectedAt == null &&
        (condition == RentalRetrievalInspection.WaitingRepair ||
         condition == RentalRetrievalInspection.Available && Outcome == RentalRetrievalOutcome.Removed);
}

public sealed class RentalRetrievalEvent
{
    public int Id { get; set; }
    public int RetrievalId { get; set; }
    public int ActorId { get; set; }
    public DateTimeOffset At { get; set; }
    public int Revision { get; set; }
    public string Action { get; set; } = "";
    public string? PayloadJson { get; set; }
}

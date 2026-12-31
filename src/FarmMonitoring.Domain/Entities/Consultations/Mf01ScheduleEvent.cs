namespace FarmMonitoring.Domain.Entities;

// Append-only evidence. Current plans remain on the proposal, job or retrieval.
public sealed class Mf01ScheduleEvent
{
    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public int ResourceId { get; set; }
    public int Revision { get; set; }
    public int? TripId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public int? ActorId { get; set; }
    public int? PreviousEmployeeId { get; set; }
    public int EmployeeId { get; set; }
    public DateTimeOffset PreviousAt { get; set; }
    public DateTimeOffset AppointmentAt { get; set; }
    public string? Note { get; set; }
    public string? Source { get; set; }
    public string? ResumeStatus { get; set; }
    public int? ResponsibleId { get; set; }
}

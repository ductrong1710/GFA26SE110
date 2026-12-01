namespace FarmMonitoring.Domain.Entities;

public enum OnlineReportStatus { Draft, Pending, Returned, Approved }

public sealed class OnlineConsultationReport
{
    public int Id { get; set; }
    public int ConsultationId { get; set; }
    public int EngineerId { get; set; }
    public int Revision { get; set; }
    public int Version { get; set; }
    public OnlineReportStatus Status { get; set; }
    public string ContentJson { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public int? ReviewerId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

namespace FarmMonitoring.Domain.Entities;

public enum RentalAdjustmentStatus { WAITING_RETURN, WAITING_ASSIGNMENT, WAITING_ACCEPTANCE, ADJUSTING, WAITING_REVIEW, COMPLETED }

public sealed class RentalAdjustment
{
    public int Id { get; set; }
    public int ConsultationId { get; init; }
    public int SourceProposalId { get; init; }
    public int SourceReportId { get; init; }
    public int? DraftReportId { get; set; }
    public int RequestedBy { get; init; }
    public string Reason { get; init; } = "";
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public RentalAdjustmentStatus Status { get; set; }
}
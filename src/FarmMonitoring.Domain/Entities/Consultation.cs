namespace FarmMonitoring.Domain.Entities;

public enum ConsultationStatus { NEW, IN_PROGRESS, COMPLETED, CANCELLED, PENDING_ACCEPTANCE, NEEDS_REASSIGNMENT }
public enum ConsultationAction { SUBMITTED, CLAIMED, FOLLOW_UP, SURVEY_RECORDED, CUSTOMER_BOUND, PROPOSAL_CREATED, PLAN_CONFIRMED, DEPOSIT_CONFIRMED, INSTALLATION_SUBMITTED, INSTALLATION_APPROVED, INSTALLATION_RETURNED, CHANNEL_CHANGED, ASSIGNED, RETURN_REQUESTED, RETURN_APPROVED, RETURN_REJECTED, CLOSED, REASSIGNED, ASSIGNMENT_ACCEPTED, ASSIGNMENT_REJECTED, ASSIGNMENT_EXPIRED, ASSIGNMENT_REPLACED, PROCESSING_CHANNEL_SELECTED, SITE_VISIT_DEPARTED, SITE_VISIT_ARRIVED, SURVEY_REPORT_SUBMITTED, SURVEY_REPORT_APPROVED, SURVEY_REPORT_RETURNED, SITE_VISIT_COMPLETED, SITE_VISIT_SURVEY_STARTED, RENTAL_RESUMED, RENTAL_CANCELLED, RENTAL_ADJUSTMENT_REQUESTED, CANCEL_REQUESTED, CANCEL_APPROVED, CANCEL_REJECTED, CROP_RECONSULTATION_REQUESTED }

public sealed class Consultation
{
    public int Id { get; set; }
    public string? PreferredChannel { get; set; }
    public string? Channel { get; set; }
    public string CustomerName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string? Email { get; set; }
    public string FarmLocation { get; set; } = "";
    public decimal? FarmArea { get; set; }
    public string ServiceNeed { get; set; } = "";
    public string? CropType { get; set; }
    public string Content { get; set; } = "";
    public ConsultationStatus Status { get; set; }
    public int? EngineerId { get; set; }
    public User? Engineer { get; set; }
    public int? OwnerId { get; set; }
    public User? Owner { get; set; }
    public int? FarmId { get; set; }
    public Farm? Farm { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? ProcessingChannel => History.LastOrDefault(x => x.Action == ConsultationAction.PROCESSING_CHANNEL_SELECTED)?.Notes ?? Channel ?? PreferredChannel;
    public int ProcessingVersion => History.Count(x => x.Action == ConsultationAction.PROCESSING_CHANNEL_SELECTED);
    public DateTimeOffset? SiteVisitCompletedAt(int revision) => History.LastOrDefault(x =>
        x.Action == ConsultationAction.SITE_VISIT_COMPLETED && x.Notes == revision.ToString(System.Globalization.CultureInfo.InvariantCulture))?.CreatedAt;
    public List<ConsultationHistory> History { get; set; } = [];
}

public sealed class ConsultationHistory
{
    public int Id { get; set; }
    public int ConsultationId { get; set; }
    public Consultation Consultation { get; set; } = null!;
    public int? UserId { get; set; }
    public User? User { get; set; }
    public ConsultationAction Action { get; set; }
    public ConsultationStatus Status { get; set; }
    public string? Notes { get; set; }
    public string? ContactResult { get; set; }
    public string? NextAction { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

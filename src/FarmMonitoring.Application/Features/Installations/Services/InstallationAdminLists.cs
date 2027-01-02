using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Installations;

public sealed class InstallationAdminListQuery : PageQuery
{
    public string? Status { get; init; }
    public string? Sort { get; init; }
}

public sealed record AdminInstallationRequestRow(int? RequestId, int? ProposalId, string CustomerName, string FarmName,
    string? TechnicianName, DateTimeOffset? RequestedInstallationAt, string Status, string? JobStatus, int? ZoneExpansionId = null)
{ public string? SupplementStatus { get; init; } }

public sealed record AdminInstallationReportRow(int Id, int JobId, string CustomerName, string FarmName, string TechnicianName,
    int Revision, int? TripId, int? TripNumber, bool? FieldComplete, DateTimeOffset CreatedAt, bool? Approved, DateTimeOffset? ConfirmedAt, int? ZoneExpansionId = null);

public sealed record AdminInstallationAcceptanceRow(int Id, int JobId, string CustomerName, string FarmName,
    int ReportRevision, DateTimeOffset OpenedAt, string Outcome, string? Resolution, int? ZoneExpansionId = null);

public static class InstallationListGroups
{
    public static InstallationJobStatus[]? JobStatuses(string? group) => group switch
    {
        "IN_FLIGHT" => [InstallationJobStatus.ASSIGNED, InstallationJobStatus.PENDING_ACCEPTANCE, InstallationJobStatus.ACCEPTED,
            InstallationJobStatus.STOCK_REVIEW, InstallationJobStatus.READY_TO_TRAVEL, InstallationJobStatus.AWAITING_DEVICE_RECEIPT,
            InstallationJobStatus.TRAVELING, InstallationJobStatus.AT_FARM, InstallationJobStatus.IN_PROGRESS],
        "NEEDS_ACTION" => [InstallationJobStatus.DECLINED, InstallationJobStatus.ACCEPTANCE_EXPIRED, InstallationJobStatus.REWORK,
            InstallationJobStatus.WAITING_SUPPLEMENT, InstallationJobStatus.AWAITING_ACCEPTANCE_RESOLUTION],
        "HANDED_OFF" => [InstallationJobStatus.REPORT_SUBMITTED, InstallationJobStatus.OWNER_CONFIRMED, InstallationJobStatus.APPROVED,
            InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE, InstallationJobStatus.AWAITING_CONTRACT_CONFIRMATION,
            InstallationJobStatus.AWAITING_RENTAL_BALANCE],
        _ => null
    };
}

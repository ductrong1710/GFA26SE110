using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;

namespace FarmMonitoring.Application.Features.Rentals;

public sealed record ZoneExpansionRequest(int ContractId, string ZoneName, string Crop, decimal AreaHa,
    string Monitoring, int Months, int Days, string? Phone, string? Notes);
public sealed record ZoneExpansionDecision(int Version, string Sha256, bool Accepted);
public sealed record ZoneExpansionContractOption(int Id, DateTimeOffset EndsAt);
public sealed record ZoneExpansionEligibility(int FarmId, string Farm, string? Address, string Customer, string Email, string? Phone,
    ZoneExpansionContractOption[] Contracts);
public sealed record ZoneExpansionQuoteSnapshot(ZoneExpansionTerm.Term Term, ZoneCropFlexSnapshot? CropFlex,
    ApprovedRentalDevice[] Devices, int RequestedMonths, int RequestedDays, string ZoneName);
public sealed record ZoneExpansionQuoteView(int Version, string Sha256, DateTimeOffset ExpiresAt, long AmountVnd,
    DateTimeOffset? AcceptedAt, DateTimeOffset? PublishedAt, ZoneExpansionQuoteSnapshot Snapshot, string? Terms,
    bool TermsReviewRequired = false);
public sealed record ZoneExpansionReferenceZone(int Id, string Name, BoundaryPolygon? Boundary);
public sealed record ZoneExpansionListItem(int Id, string ZoneName, string Status, DateTimeOffset? ActivatedAt);
public sealed record ZoneExpansionView(int Id, int ConsultationId, int ContractId, int? ProposalId, int? JobId, int? RequestId,
    int FarmId, string FarmName, string? FarmAddress, DateTimeOffset ContractEndsAt, BoundaryPolygon? FarmBoundary, ZoneExpansionReferenceZone[] ExistingZones,
    string ZoneName, string? Crop, decimal? AreaHa, int Months, int Days, string Status, string? Note,
    ZoneExpansionQuoteView? Estimate, ZoneExpansionQuoteView? Final, bool IsOwner);
public interface IZoneExpansionRepository
{
    Task<ZoneExpansionEligibility> EligibilityAsync(int actor, int farmId, CancellationToken ct);
    Task<int> CreateAsync(int actor, int farmId, ZoneExpansionRequest input, CancellationToken ct);
    Task<ZoneExpansionView> GetAsync(int id, int actor, CancellationToken ct);
    Task<RentalExceptionEvidence> ExceptionEvidenceAsync(int id, int actor, CancellationToken ct);
    Task<ZoneExpansionView?> ForConsultationAsync(int id, int actor, CancellationToken ct);
    Task<ZoneExpansionListItem[]> ListAsync(int actor, int? farmId, int? contractId, CancellationToken ct);
    Task DecideAsync(int id, int actor, ZoneExpansionDecision input, bool final, CancellationToken ct);
    Task RenewAsync(int id, int actor, CancellationToken ct);
    Task QuoteFinalAsync(int id, int actor, CancellationToken ct);
    Task<object> CheckoutAsync(int id, int actor, CancellationToken ct);
    Task<object[]> PaymentsAsync(int id, int actor, CancellationToken ct);
    Task ReconcileAsync(int id, long order, int actor, CancellationToken ct);
    Task RetryAsync(int id, int actor, CancellationToken ct);
    Task<byte[]> AppendixAsync(int id, int version, int actor, CancellationToken ct);
}

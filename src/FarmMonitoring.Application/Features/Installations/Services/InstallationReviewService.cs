using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using System.Text.Json;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record InstallationReviewRequest(string Note);
public sealed class InstallationRequestQuery : PageQuery
{
    public string? Status { get; init; }
}
public sealed record InstallationSummary(int Id, int ConsultationId, int ProposalId, int FarmId, int OwnerId, string Status,
    DateTimeOffset SubmittedAt, string CustomerName, string FarmName, DateTimeOffset? RequestedInstallationAt,
    string? TechnicianName, string? JobStatus)
{ public string? SupplementStatus { get; init; } }
public sealed record InstallationAssignment(int Id, string TechnicianName);
public sealed record InstallationZone(int Id, string Name, int? RentalMonths);
public sealed record InstallationDetail(int Id, int ConsultationId, int ProposalId, int FarmId, int OwnerId, string Status,
    DateTimeOffset SubmittedAt, int? RentalMonths, DateTimeOffset? RequestedInstallationAt, string? PlanConfirmationNote,
    string? DepositConfirmationNote, int? ReviewedByUserId, DateTimeOffset? ReviewedAt, string? ReviewNote, IReadOnlyList<ProposalLineResponse> Lines,
    IReadOnlyList<EvidenceImageData> DepositBills, bool RequiresAcceptance, string CustomerName, string? Phone, string? Email,
    string FarmName, string FarmLocation, IReadOnlyList<InstallationZone> Zones, DateTimeOffset? DepositConfirmedAt,
    DossierPayment? Payment, InstallationAssignment? Assignment, int? RentalSupplementId = null, int? ZoneExpansionId = null,
    int? CropConversionEstimateId = null, int? CropConversionId = null);

public sealed class InstallationReviewValidator : AbstractValidator<InstallationReviewRequest>
{
    public InstallationReviewValidator() => RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
}

public sealed class InstallationReviewService(IInstallationRepository repository, ICurrentUser current, IAuthRepository users,
    ConsultationService consultations, IValidator<PageQuery> pages, IValidator<InstallationReviewRequest> validator, TimeProvider clock,
    IFarmAccessRepository farmAccess)
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
    public async Task<PagedResult<InstallationSummary>> ListAsync(InstallationRequestQuery query, CancellationToken ct)
    {
        var id = Actor;
        var user = await users.GetUserByIdAsync(id, ct);
        if (user is not { IsActive: true }) throw new AccessDeniedException("Bạn không có quyền truy cập.");
        await pages.ValidateAndThrowAsync(query, ct);
        if (!string.IsNullOrEmpty(query.Status) && query.Status is not ("SUBMITTED" or "RETURNED" or "READY_TO_ASSIGN" or "WAITING_CONTRACT_SIGNATURE") &&
            !Enum.GetNames<InstallationJobStatus>().Contains(query.Status))
            throw new ValidationException("Trạng thái yêu cầu lắp đặt không hợp lệ.");
        var admin = user.UserRoles.Any(x => x.Role.Name == RoleNames.FarmAdministrator);
        if (!admin && !user.UserRoles.Any(x => x.Role.Name == RoleNames.FarmOwner)) throw AccessDeniedException.OutsideScope();
        return await repository.ListAsync(id, admin, query, ct);
    }
    public async Task<PagedResult<AdminInstallationRequestRow>> ListAdminRequestsAsync(InstallationAdminListQuery query, CancellationToken ct)
    {
        await ValidateAdminListAsync(query, [ "PENDING", "ASSIGNED", "NEEDS_ACTION" ], ct);
        return await repository.ListAdminRequestsAsync(query, ct);
    }

    public async Task<PagedResult<AdminInstallationReportRow>> ListAdminReportsAsync(InstallationAdminListQuery query, CancellationToken ct)
    {
        await ValidateAdminListAsync(query, ["PENDING", "APPROVED", "RETURNED"], ct);
        if (!string.IsNullOrEmpty(query.Sort) && query.Sort is not ("asc" or "desc"))
            throw new ValidationException("Thứ tự thời điểm gửi báo cáo không hợp lệ.");
        return await repository.ListAdminReportsAsync(query, ct);
    }

    public async Task<AdminInstallationReportRow> GetAdminReportAsync(int jobId, int reportId, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        return await repository.GetAdminReportAsync(jobId, reportId, ct)
            ?? throw new NotFoundException("Không tìm thấy báo cáo lắp đặt.");
    }

    public async Task<PagedResult<AdminInstallationAcceptanceRow>> ListAdminAcceptancesAsync(InstallationAdminListQuery query, CancellationToken ct)
    {
        await ValidateAdminListAsync(query, Enum.GetNames<InstallationAcceptanceOutcome>(), ct);
        return await repository.ListAdminAcceptancesAsync(query, ct);
    }

    private async Task ValidateAdminListAsync(InstallationAdminListQuery query, string[] statuses, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        await pages.ValidateAndThrowAsync(query, ct);
        if (!string.IsNullOrEmpty(query.Status) && !statuses.Contains(query.Status))
            throw new ValidationException("Nhóm trạng thái không hợp lệ.");
    }

    private async Task RequireAdminAsync(CancellationToken ct)
    {
        var user = await users.GetUserByIdAsync(Actor, ct);
        if (user is not { IsActive: true } || user.UserRoles.All(x => x.Role.Name != RoleNames.FarmAdministrator))
            throw AccessDeniedException.OutsideScope();
    }

    public async Task<InstallationDetail> GetAsync(int id, CancellationToken ct)
    {
        var row = await repository.GetAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy yêu cầu lắp đặt.");
        if (row.RentalSupplementId.HasValue || row.CropConversionEstimateId.HasValue)
        {
            var actor = await users.GetUserByIdAsync(Actor, ct);
            if (actor is not { IsActive: true } || !actor.UserRoles.Any(x => x.Role.Name == RoleNames.FarmAdministrator) &&
                (row.OwnerId != Actor || row.CropConversionEstimateId.HasValue &&
                    (!actor.UserRoles.Any(x => x.Role.Name == RoleNames.FarmOwner) ||
                     !await farmAccess.IsUserAssignedToFarmAsync(Actor, row.FarmId, ct))))
                throw AccessDeniedException.OutsideScope();
            var job = await repository.GetAssignmentAsync(id, ct);
            return new(row.Id, 0, 0, row.FarmId, row.OwnerId, row.Status.ToString(), row.SubmittedAt, null, null,
                null, null, row.ReviewedByUserId, row.ReviewedAt, row.ReviewNote, [], [], true, row.Owner.FullName,
                null, null, row.Farm.Name, row.Farm.Description ?? "", [], null, null, job, row.RentalSupplementId,
                CropConversionEstimateId: row.CropConversionEstimateId, CropConversionId: row.CropConversionEstimate?.ConversionId);
        }
        await consultations.EnsureRecordReadAsync(row.Proposal.ConsultationId, ct);
        var assignment = await repository.GetAssignmentAsync(id, ct);
        var expansion = await repository.GetZoneExpansionIdAsync(row.ProposalId!.Value, ct);
        var payment = expansion == null && row.SurveyZoneLinksJson is not null ? await repository.GetPaymentAsync(row.ProposalId!.Value, ct) : null;
        return Response(row, assignment, payment) with { ZoneExpansionId = expansion };
    }
    public async Task<InstallationDetail> ReviewAsync(int id, bool approve, InstallationReviewRequest request, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await repository.ReviewAsync(id, Actor, approve, request.Note.Trim(), clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }
    private static InstallationDetail Response(InstallationRequest row, InstallationAssignment? assignment, DossierPayment? payment) => new(row.Id, row.Proposal.ConsultationId, row.ProposalId!.Value,
        row.FarmId, row.OwnerId, row.Status.ToString(), row.SubmittedAt, row.Proposal.RentalMonths, row.Proposal.RequestedInstallationAt,
        row.Proposal.PlanConfirmationNote, row.Proposal.DepositConfirmationNote, row.ReviewedByUserId, row.ReviewedAt, row.ReviewNote,
        row.Proposal.Lines.OrderBy(x => x.Id).Select(x => new ProposalLineResponse(x.Id, x.SurveyZoneId, x.DeviceType, x.Quantity, x.InstallationLocation, x.PublicContentId, x.PriceRevision, x.MonthlyRentVnd, x.ProductName, x.EquipmentScope)).ToArray(),
        JsonSerializer.Deserialize<EvidenceImageData[]>(row.Proposal.DepositBillsJson ?? "[]") ?? [],
        row.SurveyZoneLinksJson is not null, row.Proposal.Consultation.CustomerName, row.Proposal.Consultation.Phone,
        row.Proposal.Consultation.Email, row.Farm.Name, row.Proposal.Survey.FarmLocation, Zones(row.Proposal),
        row.Proposal.DepositConfirmedAt, payment, assignment);

    private static IReadOnlyList<InstallationZone> Zones(DeviceProposal proposal)
    {
        if (proposal.ApprovedRentalZonesJson is { } json)
            return (JsonSerializer.Deserialize<ApprovedRentalZone[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [])
                .Select(x => new InstallationZone(x.SurveyZoneId, x.Name, x.RentalMonths)).ToArray();
        return proposal.Lines.Select(x => x.SurveyZone).OfType<SurveyZone>().DistinctBy(x => x.Id).OrderBy(x => x.Id)
            .Select(x => new InstallationZone(x.Id, x.Name, proposal.RentalMonths)).ToArray();
    }
}

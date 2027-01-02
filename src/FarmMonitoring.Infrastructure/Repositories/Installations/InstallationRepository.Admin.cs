using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationRepository
{
    public async Task<PagedResult<AdminInstallationRequestRow>> ListAdminRequestsAsync(
        InstallationAdminListQuery query, CancellationToken ct)
    {
        var requests = from request in db.InstallationRequests.AsNoTracking()
                       join assigned in db.InstallationJobs on request.Id equals assigned.InstallationRequestId into assignments
                       from job in assignments.DefaultIfEmpty()
                       join assignedUser in db.Users on job.TechnicianId equals assignedUser.Id into technicians
                       from technician in technicians.DefaultIfEmpty()
                       where request.CropConversionEstimateId == null || request.Status != InstallationRequestStatus.CANCELLED
                       let retry = request.Status == InstallationRequestStatus.RETURNED ||
                           job != null && (job.Status == InstallationJobStatus.DECLINED || job.Status == InstallationJobStatus.ACCEPTANCE_EXPIRED)
                       let waitingSignature = job == null && request.Status == InstallationRequestStatus.APPROVED &&
                           request.SurveyZoneLinksJson != null && !db.Set<RentalZoneExpansion>().Any(e => e.ProposalId == request.ProposalId) && !db.Set<ElectronicRental>().Any(r => r.RequestId == request.Id &&
                               r.Documents.OrderByDescending(d => d.Version).Select(d => d.AcceptedAt).FirstOrDefault() != null)
                       select new
                       {
                           RequestId = (int?)request.Id,
                           request.ProposalId,
                           CustomerName = request.ProposalId != null ? request.Proposal.Consultation.CustomerName : request.Owner.FullName,
                           FarmName = request.Farm.Name,
                           TechnicianName = technician == null ? null : technician.FullName,
                           RequestedInstallationAt = request.ProposalId != null ? request.Proposal.RequestedInstallationAt : null,
                           Status = (InstallationRequestStatus?)request.Status,
                           JobStatus = job == null ? (InstallationJobStatus?)null : job.Status,
                           WaitingSignature = waitingSignature,
                           Group = retry ? "NEEDS_ACTION" : job == null ? "PENDING" : "ASSIGNED",
                           ExpansionId = db.Set<RentalZoneExpansion>().Where(e => e.ProposalId == request.ProposalId && request.ProposalId != null).Select(e => (int?)e.Id).FirstOrDefault(),
                           SortAt = request.SubmittedAt
                       };
        var paid = from proposal in InstallationDossierRepository.PendingPaidPlans(db)
                   join deposit in InstallationDossierRepository.VerifiedDeposits(db) on (int?)proposal.Id equals deposit.ProposalId
                   select new
                   {
                       RequestId = (int?)null,
                       ProposalId = (int?)proposal.Id,
                       proposal.Consultation.CustomerName,
                       proposal.Survey.FarmName,
                       TechnicianName = (string?)null,
                       proposal.RequestedInstallationAt,
                       Status = (InstallationRequestStatus?)null,
                       JobStatus = (InstallationJobStatus?)null,
                       WaitingSignature = false,
                       Group = "PENDING",
                       ExpansionId = (int?)null,
                       SortAt = deposit.PaidAt!.Value
                   };
        var rows = requests.Concat(paid);
        if (!string.IsNullOrEmpty(query.Status)) rows = rows.Where(x => x.Group == query.Status);
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var pattern = SearchPattern(search);
            _ = int.TryParse(search.TrimStart('#'), out var id);
            rows = rows.Where(x => x.RequestId == id || x.RequestId == null && x.ProposalId == id ||
                EF.Functions.ILike(x.CustomerName, pattern) || EF.Functions.ILike(x.FarmName, pattern) ||
                x.TechnicianName != null && EF.Functions.ILike(x.TechnicianName, pattern));
        }
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.SortAt).ThenByDescending(x => x.RequestId).ThenByDescending(x => x.ProposalId)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct);
        var supplemental = await RequestSupplementStatesAsync(items.Where(x => x.RequestId != null &&
            x.JobStatus is InstallationJobStatus.WAITING_SUPPLEMENT or InstallationJobStatus.REPORT_SUBMITTED)
            .Select(x => x.RequestId!.Value).ToArray(), ct);
        return new(items.Select(x => new AdminInstallationRequestRow(x.RequestId, x.ProposalId, x.CustomerName, x.FarmName,
            x.TechnicianName, x.RequestedInstallationAt, x.Status?.ToString() ?? "WAITING_CONFIRMATION",
            x.Status == InstallationRequestStatus.RETURNED ? null :
                x.JobStatus?.CurrentStatus().ToString() ?? (x.WaitingSignature ? "WAITING_CONTRACT_SIGNATURE" : null), x.ExpansionId) { SupplementStatus = x.RequestId is int requestId ? supplemental.GetValueOrDefault(requestId) : null }).ToArray(),
            total, query.Page, query.PageSize);
    }

    private IQueryable<AdminInstallationReportRow> ProjectAdminReports(IQueryable<InstallationReport> reports) =>
        from report in reports
        join technician in db.Users on report.TechnicianId equals technician.Id
        join fieldTrip in db.Set<InstallationTrip>() on report.FieldTripId equals (int?)fieldTrip.Id into trips
        from trip in trips.DefaultIfEmpty()
        let request = report.Job.InstallationRequest
        select new AdminInstallationReportRow(report.Id, report.JobId,
            request.ProposalId != null ? request.Proposal.Consultation.CustomerName : request.Owner.FullName,
            request.Farm.Name, technician.FullName, report.Revision, report.FieldTripId, trip == null ? null : trip.Number,
            report.FieldComplete, report.CreatedAt, report.Approved, report.ConfirmedAt,
            db.Set<RentalZoneExpansion>().Where(e => e.ProposalId == request.ProposalId && request.ProposalId != null).Select(e => (int?)e.Id).FirstOrDefault());

    public async Task<PagedResult<AdminInstallationReportRow>> ListAdminReportsAsync(
        InstallationAdminListQuery query, CancellationToken ct)
    {
        var rows = db.InstallationReports.AsNoTracking();
        rows = query.Status switch
        {
            "PENDING" => rows.Where(x => x.Approved == null),
            "APPROVED" => rows.Where(x => x.Approved == true),
            "RETURNED" => rows.Where(x => x.Approved == false),
            _ => rows
        };
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var pattern = SearchPattern(search);
            _ = int.TryParse(search.TrimStart('#'), out var id);
            rows = rows.Where(x => x.Id == id || x.JobId == id || EF.Functions.ILike(x.Job.InstallationRequest.Farm.Name, pattern) ||
                EF.Functions.ILike(x.Job.InstallationRequest.ProposalId != null
                    ? x.Job.InstallationRequest.Proposal.Consultation.CustomerName : x.Job.InstallationRequest.Owner.FullName, pattern) ||
                db.Users.Any(u => u.Id == x.TechnicianId && EF.Functions.ILike(u.FullName, pattern)));
        }
        var total = await rows.CountAsync(ct);
        var ordered = query.Sort switch
        {
            "asc" => rows.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            "desc" => rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            _ => rows.OrderByDescending(x => x.Approved == null).ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
        };
        var items = await ProjectAdminReports(ordered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }

    public Task<AdminInstallationReportRow?> GetAdminReportAsync(int jobId, int reportId, CancellationToken ct) =>
        ProjectAdminReports(db.InstallationReports.AsNoTracking().Where(x => x.JobId == jobId && x.Id == reportId))
            .SingleOrDefaultAsync(ct);

    public async Task<PagedResult<AdminInstallationAcceptanceRow>> ListAdminAcceptancesAsync(
        InstallationAdminListQuery query, CancellationToken ct)
    {
        var rounds = db.Set<InstallationAcceptance>().AsNoTracking();
        var rows = rounds.Where(round => !rounds.Any(newer => newer.JobId == round.JobId &&
            (newer.ReportRevision > round.ReportRevision || newer.ReportRevision == round.ReportRevision && newer.Id > round.Id)));
        if (Enum.TryParse<InstallationAcceptanceOutcome>(query.Status, out var status))
            rows = rows.Where(x => x.Outcome == status);
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var pattern = SearchPattern(search);
            _ = int.TryParse(search.TrimStart('#'), out var id);
            rows = rows.Where(x => x.JobId == id || x.Id == id ||
                EF.Functions.ILike(x.Job.InstallationRequest.Farm.Name, pattern) ||
                EF.Functions.ILike(x.Job.InstallationRequest.ProposalId != null
                    ? x.Job.InstallationRequest.Proposal.Consultation.CustomerName : x.Job.InstallationRequest.Owner.FullName, pattern));
        }
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.OpenedAt).ThenByDescending(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new AdminInstallationAcceptanceRow(x.Id, x.JobId, x.Job.InstallationRequest.ProposalId != null
                ? x.Job.InstallationRequest.Proposal.Consultation.CustomerName : x.Job.InstallationRequest.Owner.FullName,
                x.Job.InstallationRequest.Farm.Name, x.ReportRevision, x.OpenedAt, x.Outcome.ToString(),
                x.Resolution == null ? null : x.Resolution.ToString(),
                db.Set<RentalZoneExpansion>().Where(e => e.ProposalId == x.Job.InstallationRequest.ProposalId && x.Job.InstallationRequest.ProposalId != null).Select(e => (int?)e.Id).FirstOrDefault())).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }

    private static string SearchPattern(string search) =>
        "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}

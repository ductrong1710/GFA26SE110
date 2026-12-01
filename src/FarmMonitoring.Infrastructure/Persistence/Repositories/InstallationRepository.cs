using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationRepository(AppDbContext db) : IInstallationRepository
{
    public async Task<PagedResult<InstallationSummary>> ListAsync(int actorId, bool admin, bool engineer, InstallationRequestQuery query, CancellationToken ct)
    {
        var farms = FarmAccessQuery.AssignedFarmIds(db, actorId);
        var rows = from request in db.InstallationRequests.AsNoTracking()
                   where request.CropConversionEstimateId == null && (admin || engineer && request.Proposal.Consultation.EngineerId == actorId ||
                       request.OwnerId == actorId && farms.Contains(request.FarmId))
                   join assignedJob in db.InstallationJobs on request.Id equals assignedJob.InstallationRequestId into jobs
                   from job in jobs.DefaultIfEmpty()
                   join assignedUser in db.Users on job.TechnicianId equals assignedUser.Id into technicians
                   from technician in technicians.DefaultIfEmpty()
                   select new { Request = request, Job = job, Technician = technician,
                       ContractPending = request.SurveyZoneLinksJson != null && !db.Set<RentalDocument>()
                           .Any(d => d.AcceptedAt != null && db.Set<ElectronicRental>()
                               .Any(r => r.Id == d.ElectronicRentalId && r.RequestId == request.Id)) };
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            int.TryParse(search.TrimStart('#'), out var id);
            rows = rows.Where(x => x.Request.Id == id || EF.Functions.ILike(x.Request.Proposal.Consultation.CustomerName, pattern) ||
                EF.Functions.ILike(x.Request.Farm.Name, pattern) ||
                (x.Technician != null && EF.Functions.ILike(x.Technician.FullName, pattern)));
        }
        switch (query.Status)
        {
            case "READY_TO_ASSIGN":
                rows = rows.Where(x => x.Request.Status == InstallationRequestStatus.APPROVED && x.Job == null && !x.ContractPending);
                break;
            case "WAITING_CONTRACT_SIGNATURE":
                rows = rows.Where(x => x.Request.Status == InstallationRequestStatus.APPROVED && x.Job == null && x.ContractPending);
                break;
            case "SUBMITTED":
                rows = rows.Where(x => x.Request.Status == InstallationRequestStatus.SUBMITTED);
                break;
            case "RETURNED":
                rows = rows.Where(x => x.Request.Status == InstallationRequestStatus.RETURNED);
                break;
            case { Length: > 0 } status when Enum.TryParse<InstallationJobStatus>(status, out var jobStatus):
                jobStatus = jobStatus.CurrentStatus();
                rows = rows.Where(x => x.Job != null && (x.Job.Status == jobStatus ||
                    (jobStatus == InstallationJobStatus.READY_TO_TRAVEL && x.Job.Status == InstallationJobStatus.AWAITING_DEVICE_RECEIPT)));
                break;
        }
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Request.SubmittedAt).ThenByDescending(x => x.Request.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new InstallationSummary(x.Request.Id, x.Request.ProposalId == null ? 0 : x.Request.Proposal.ConsultationId, x.Request.ProposalId ?? 0,
                x.Request.FarmId, x.Request.OwnerId, x.Request.Status.ToString(), x.Request.SubmittedAt,
                x.Request.ProposalId == null ? x.Request.Owner.FullName : x.Request.Proposal.Consultation.CustomerName, x.Request.Farm.Name,
                x.Request.ProposalId == null ? null : x.Request.Proposal.RequestedInstallationAt,
                x.Technician == null ? null : x.Technician.FullName,
                x.Job != null ? x.Job.Status.CurrentStatus().ToString()
                    : x.Request.Status == InstallationRequestStatus.APPROVED && x.ContractPending ? "WAITING_CONTRACT_SIGNATURE" : null)).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }
    public Task<InstallationRequest?> GetAsync(int id, CancellationToken ct) => db.InstallationRequests.AsNoTracking()
        .Include(x => x.Farm).Include(x => x.Owner).Include(x => x.RentalSupplement).ThenInclude(x => x!.RentalZone)
        .Include(x => x.Proposal).ThenInclude(x => x.Consultation)
        .Include(x => x.Proposal).ThenInclude(x => x.Survey)
        .Include(x => x.Proposal).ThenInclude(x => x.Lines).ThenInclude(x => x.SurveyZone)
        .SingleOrDefaultAsync(x => x.Id == id && x.CropConversionEstimateId == null, ct);

    public Task<InstallationAssignment?> GetAssignmentAsync(int id, CancellationToken ct) =>
        (from job in db.InstallationJobs.AsNoTracking()
         join technician in db.Users on job.TechnicianId equals technician.Id
         where job.InstallationRequestId == id
         select new InstallationAssignment(job.Id, technician.FullName)).SingleOrDefaultAsync(ct);

    public Task<int?> GetZoneExpansionIdAsync(int proposalId, CancellationToken ct) => db.Set<RentalZoneExpansion>()
        .Where(x => x.ProposalId == proposalId).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);

    public async Task<DossierPayment?> GetPaymentAsync(int proposalId, CancellationToken ct)
    {
        var payment = await (from transaction in db.Set<PayOsTransaction>().AsNoTracking()
                             join hold in db.Set<RentalStockHold>() on transaction.RentalStockHoldId equals (int?)hold.Id
                             join deposit in db.Set<RentalDeposit>() on hold.Id equals deposit.HoldId
                             where transaction.RentalProposalId == proposalId && hold.DeviceProposalId == proposalId &&
                                 transaction.PaymentType == "RENTAL_DEPOSIT" && transaction.Status == "SUCCEEDED" &&
                                 transaction.PaidAt != null && transaction.VerifiedAt != null
                             orderby transaction.PaidAt descending, transaction.Id descending
                             select new { transaction.OrderCode, transaction.PaidAt, deposit.RentalVnd, deposit.DepositVnd,
                                 deposit.CropFlexFeeVnd, transaction.AmountVnd, deposit.RemainingVnd, HoldStatus = hold.Status })
            .FirstOrDefaultAsync(ct);
        return payment is null ? null : new(payment.OrderCode.ToString(), payment.PaidAt!.Value, payment.RentalVnd,
            payment.DepositVnd, payment.CropFlexFeeVnd, payment.AmountVnd, payment.RemainingVnd, payment.HoldStatus.ToString());
    }

    public async Task ReviewAsync(int id, int actorId, bool approve, string note, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var actor = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (actor is not { IsActive: true } || !await db.UserRoles.AnyAsync(x => x.UserId == actorId && x.Role.Name == RoleNames.FarmAdministrator, ct))
            throw new AccessDeniedException("Administrator access required.");
        var consultationId = await db.InstallationRequests.Where(x => x.Id == id).Select(x => (int?)x.Proposal.ConsultationId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Installation request not found.");
        // Match proposal mutations: lock the consultation before the request to serialize return/resubmission.
        var consultation = await db.Consultations.FromSqlInterpolated($"SELECT * FROM consultations WHERE id = {consultationId} FOR UPDATE").SingleAsync(ct);
        var row = await db.InstallationRequests.FromSqlInterpolated($"SELECT * FROM installation_requests WHERE id = {id} FOR UPDATE").SingleAsync(ct);
        if (row.Status != InstallationRequestStatus.SUBMITTED) throw new ConflictException("Only submitted installation requests can be reviewed.");
        if (approve)
        {
            var proposal = await db.DeviceProposals.Include(x => x.Lines).SingleAsync(x => x.Id == row.ProposalId, ct);
            if (proposal.Status != ProposalStatus.SUBMITTED || proposal.PlanConfirmedAt is null || proposal.DepositConfirmedAt is null || proposal.Lines.Count == 0)
                throw new BusinessRuleException("Confirmed plan, deposit and device information are required.");
            if (proposal.RequestedInstallationAt <= now) throw new BusinessRuleException("Requested schedule has passed. Return the request for correction.");
            if (!await db.Farms.AnyAsync(x => x.Id == row.FarmId && x.IsActive, ct) || !await FarmAccessQuery.AssignedFarmIds(db, row.OwnerId).ContainsAsync(row.FarmId, ct))
                throw new BusinessRuleException("An active farm and currently authorized customer are required.");
        }
        row.Status = approve ? InstallationRequestStatus.APPROVED : InstallationRequestStatus.RETURNED;
        row.ReviewedByUserId = actorId; row.ReviewedAt = now; row.ReviewNote = note;
        consultation.UpdatedAt = now;
        consultation.History.Add(new() { UserId = actorId, Action = approve ? ConsultationAction.INSTALLATION_APPROVED : ConsultationAction.INSTALLATION_RETURNED,
            Status = consultation.Status, Notes = $"Installation request #{id}: {note}", CreatedAt = now });
        await WorkflowNotifications.AddForUserAsync(db, row.SubmittedByUserId, approve ? "Installation request approved" : "Installation correction required",
            $"Installation request #{id} was {(approve ? "approved for scheduling" : "returned for correction")}. Open installation requests to view the decision.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

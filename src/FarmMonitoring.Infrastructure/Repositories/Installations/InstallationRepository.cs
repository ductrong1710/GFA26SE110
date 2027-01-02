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
    public async Task<PagedResult<InstallationSummary>> ListAsync(int actorId, bool admin, InstallationRequestQuery query, CancellationToken ct)
    {
        var farms = FarmAccessQuery.AssignedFarmIds(db, actorId);
        var rows = from request in db.InstallationRequests.AsNoTracking()
                   where (admin ||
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
        var supplemental = await RequestSupplementStatesAsync(items.Where(x => x.JobStatus is "WAITING_SUPPLEMENT" or "REPORT_SUBMITTED")
            .Select(x => x.Id).ToArray(), ct);
        return new(items.Select(x => x with { SupplementStatus = supplemental.GetValueOrDefault(x.Id) }).ToArray(), total, query.Page, query.PageSize);
    }

    private async Task<Dictionary<int, string>> RequestSupplementStatesAsync(int[] requestIds, CancellationToken ct)
    {
        if (requestIds.Length == 0) return new();
        var jobs = await db.InstallationJobs.AsNoTracking().Where(j => requestIds.Contains(j.InstallationRequestId))
            .Select(j => new { j.Id, j.InstallationRequestId }).ToArrayAsync(ct);
        var states = await InstallationJobRepository.SupplementStatesAsync(db, jobs.Select(j => j.Id).ToArray(), ct);
        return jobs.Where(j => states.ContainsKey(j.Id)).ToDictionary(j => j.InstallationRequestId, j => states[j.Id]);
    }
    public Task<InstallationRequest?> GetAsync(int id, CancellationToken ct) => db.InstallationRequests.AsNoTracking()
        .Include(x => x.Farm).Include(x => x.Owner).Include(x => x.RentalSupplement).ThenInclude(x => x!.RentalZone)
        .Include(x => x.CropConversionEstimate)
        .Include(x => x.Proposal).ThenInclude(x => x.Consultation)
        .Include(x => x.Proposal).ThenInclude(x => x.Survey)
        .Include(x => x.Proposal).ThenInclude(x => x.Lines).ThenInclude(x => x.SurveyZone)
        .SingleOrDefaultAsync(x => x.Id == id, ct);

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
            throw new AccessDeniedException("Cần quyền quản trị viên.");
        var consultationId = await db.InstallationRequests.Where(x => x.Id == id).Select(x => (int?)x.Proposal.ConsultationId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu lắp đặt.");
        // Match proposal mutations: lock the consultation before the request to serialize return/resubmission.
        var consultation = await db.Consultations.FromSqlInterpolated($"SELECT * FROM consultations WHERE id = {consultationId} FOR UPDATE").SingleAsync(ct);
        var row = await db.InstallationRequests.FromSqlInterpolated($"SELECT * FROM installation_requests WHERE id = {id} FOR UPDATE").SingleAsync(ct);
        if (row.Status != InstallationRequestStatus.SUBMITTED) throw new ConflictException("Chỉ được duyệt yêu cầu lắp đặt đã gửi.");
        if (approve)
        {
            var proposal = await db.DeviceProposals.Include(x => x.Lines).SingleAsync(x => x.Id == row.ProposalId, ct);
            if (proposal.Status != ProposalStatus.SUBMITTED || proposal.PlanConfirmedAt is null || proposal.DepositConfirmedAt is null || proposal.Lines.Count == 0)
                throw new BusinessRuleException("Cần có phương án đã xác nhận, tiền đặt cọc và thông tin thiết bị.");
            if (proposal.RequestedInstallationAt <= now) throw new BusinessRuleException("Lịch mong muốn đã qua. Vui lòng trả yêu cầu để chỉnh sửa.");
            if (!await db.Farms.AnyAsync(x => x.Id == row.FarmId && x.IsActive, ct) || !await FarmAccessQuery.AssignedFarmIds(db, row.OwnerId).ContainsAsync(row.FarmId, ct))
                throw new BusinessRuleException("Cần nông trại đang hoạt động và khách hàng hiện có quyền truy cập.");
        }
        row.Status = approve ? InstallationRequestStatus.APPROVED : InstallationRequestStatus.RETURNED;
        row.ReviewedByUserId = actorId; row.ReviewedAt = now; row.ReviewNote = note;
        consultation.UpdatedAt = now;
        consultation.History.Add(new() { UserId = actorId, Action = approve ? ConsultationAction.INSTALLATION_APPROVED : ConsultationAction.INSTALLATION_RETURNED,
            Status = consultation.Status, Notes = $"Yêu cầu lắp đặt #{id}: {note}", CreatedAt = now });
        if (row.SubmittedByUserId is int submitter)
            await WorkflowNotifications.AddForUserAsync(db, submitter, approve ? "Đã duyệt yêu cầu lắp đặt" : "Cần bổ sung yêu cầu lắp đặt",
                $"Yêu cầu lắp đặt #{id} {(approve ? "đã được duyệt để xếp lịch" : "đã được trả lại để bổ sung")}. Mở yêu cầu để xem quyết định.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

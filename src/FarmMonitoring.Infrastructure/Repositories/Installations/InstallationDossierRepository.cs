using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationDossierRepository(AppDbContext db, DossierCustomerProvisioner customers) : IInstallationDossierRepository
{
    public async Task<PagedResult<DossierSummary>> ListAsync(int actor, PageQuery query, CancellationToken ct)
    {
        await RequireRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var rows = db.DeviceProposals.AsNoTracking().Where(x => x.Status == ProposalStatus.WAITING_ADMIN);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            rows = rows.Where(x => x.Consultation.CustomerName.Contains(search) || x.Consultation.Phone.Contains(search) || x.Survey.FarmName.Contains(search));
        }
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.DossierSubmittedAt).ThenBy(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new DossierSummary(x.Id, x.ConsultationId, x.Revision, x.Consultation.CustomerName,
                x.Consultation.Phone, x.Survey.FarmName, x.Survey.FarmLocation, x.DossierSubmittedAt)).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }
    public async Task<DossierDecision> SubmitAsync(int id, int actor, int revision, string note,
        EvidenceImageData[] bills, DossierCustomerRequest? customer, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockActorAsync(actor, RoleNames.FarmEngineer, ct);
        var (proposal, consultation) = await LockProposalAsync(id, revision, ct);
        if (consultation.EngineerId != actor) throw new AccessDeniedException("Chỉ kỹ sư được phân công mới được thực hiện thao tác này.");
        if (proposal.Status != ProposalStatus.DEPOSIT_CONFIRMED)
            throw new ConflictException("Chỉ được gửi đề xuất đã xác nhận phương án và đặt cọc.");
        if (proposal.SourceReportId.HasValue && await db.Set<PayOsTransaction>().AnyAsync(x =>
            x.RentalProposalId == id && x.PaymentType == "RENTAL_DEPOSIT" && x.Status == "SUCCEEDED", ct))
            throw new ConflictException("Hồ sơ đã thanh toán qua PayOS do Admin xác nhận trực tiếp.");
        if (proposal.RequestedInstallationAt <= now) throw new BusinessRuleException("Thời điểm lắp đặt mong muốn đã qua. Vui lòng chỉnh sửa hồ sơ.");
        if (!await db.Set<ProposalLine>().AnyAsync(x => x.ProposalId == id, ct)) throw new BusinessRuleException("Vui lòng cung cấp thông tin thiết bị.");
        if (await db.InstallationRequests.AnyAsync(x => x.Proposal.ConsultationId == consultation.Id && x.Status != InstallationRequestStatus.RETURNED, ct))
            throw new ConflictException("Hồ sơ lắp đặt đã được gửi.");
        if (!consultation.OwnerId.HasValue)
        {
            if (customer is null) throw new BusinessRuleException("Cung cấp thông tin khách hàng để quản trị viên xét duyệt.");
            proposal.DossierCustomerName = customer.FullName.Trim();
            proposal.DossierCustomerEmail = customer.Email.Trim().ToLowerInvariant();
        }
        proposal.DepositBillsJson = JsonSerializer.Serialize(bills); proposal.DossierSubmittedAt = now;
        proposal.DossierReviewNote = null; proposal.Status = ProposalStatus.WAITING_ADMIN;
        History(consultation, actor, ConsultationAction.INSTALLATION_SUBMITTED, $"Đã gửi hồ sơ #{id} kèm chứng từ đặt cọc bên ngoài: {note}", now);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Hồ sơ lắp đặt chờ xét duyệt",
            $"Yêu cầu tư vấn #{consultation.Id}, hồ sơ #{id}: kiểm tra thông tin nông trại và chứng từ đặt cọc trước khi phân công kỹ thuật viên.", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return new(id, proposal.Status.ToString(), null);
    }
    public async Task<DossierDecision> ReviewAsync(int id, int actor, DossierReviewRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockActorAsync(actor, RoleNames.FarmAdministrator, ct);
        var (proposal, consultation) = await LockProposalAsync(id, request.ExpectedRevision, ct);
        if (proposal.Status != ProposalStatus.WAITING_ADMIN) throw new ConflictException("Chỉ được duyệt hồ sơ đang chờ.");
        InstallationRequest? installation = null;
        if (request.Approve)
        {
            if (EvidenceImages.Decode(JsonSerializer.Deserialize<EvidenceImageData[]>(proposal.DepositBillsJson ?? "[]")).Count == 0)
                throw new BusinessRuleException("Cần có chứng từ đặt cọc trước khi duyệt.");
            if (proposal.RequestedInstallationAt <= now) throw new BusinessRuleException("Lịch mong muốn đã qua. Vui lòng trả hồ sơ để chỉnh sửa.");
            if (await db.InstallationRequests.AnyAsync(x => x.Proposal.ConsultationId == consultation.Id && x.Status != InstallationRequestStatus.RETURNED, ct))
                throw new ConflictException("Yêu cầu lắp đặt đã được duyệt hoặc đã gửi.");
            await customers.EnsureAsync(consultation, proposal, actor, now, ct);
            installation = new InstallationRequest { ProposalId = id, FarmId = consultation.FarmId!.Value, OwnerId = consultation.OwnerId!.Value,
                SubmittedByUserId = proposal.CreatedByUserId, SubmittedAt = proposal.DossierSubmittedAt!.Value,
                Status = InstallationRequestStatus.APPROVED, ReviewedAt = now, ReviewedByUserId = actor, ReviewNote = request.Note.Trim() };
            db.InstallationRequests.Add(installation); proposal.Status = ProposalStatus.SUBMITTED;
        }
        else proposal.Status = ProposalStatus.RETURNED;
        proposal.DossierReviewNote = request.Note.Trim();
        History(consultation, actor, request.Approve ? ConsultationAction.INSTALLATION_APPROVED : ConsultationAction.INSTALLATION_RETURNED,
            $"Hồ sơ #{id}: {request.Note.Trim()}", now);
        await WorkflowNotifications.AddForUserAsync(db, proposal.CreatedByUserId,
            request.Approve ? "Đã duyệt hồ sơ lắp đặt" : "Cần bổ sung hồ sơ lắp đặt",
            $"Yêu cầu tư vấn #{consultation.Id}, hồ sơ #{id}: {request.Note.Trim()}", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return new(id, proposal.Status.ToString(), installation?.Id);
    }
    private async Task RequireRoleAsync(int actor, string role, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == actor && x.IsActive && x.UserRoles.Any(r => r.Role.Name == role), ct))
            throw new AccessDeniedException("Bạn không có quyền truy cập.");
    }
    private async Task LockActorAsync(int actor, string role, CancellationToken ct)
    {
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR UPDATE").SingleOrDefaultAsync(ct);
        await RequireRoleAsync(actor, role, ct);
    }
    private async Task<(DeviceProposal, Consultation)> LockProposalAsync(int id, int revision, CancellationToken ct)
    {
        var consultationId = await db.DeviceProposals.Where(x => x.Id == id).Select(x => (int?)x.ConsultationId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy hồ sơ.");
        var consultation = await db.Consultations.FromSqlInterpolated($"SELECT * FROM consultations WHERE id = {consultationId} FOR UPDATE").SingleAsync(ct);
        var proposal = await db.DeviceProposals.SingleAsync(x => x.Id == id, ct);
        if (consultation.Status != ConsultationStatus.IN_PROGRESS) throw new ConflictException("Yêu cầu tư vấn không ở trạng thái đang xử lý.");
        if (proposal.Revision != revision || await db.DeviceProposals.AnyAsync(x => x.ConsultationId == consultationId && x.Revision > revision, ct))
            throw new ConflictException("Hồ sơ đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
        var survey = await db.FarmSurveys.Where(x => x.ConsultationId == consultationId).OrderByDescending(x => x.Revision).Select(x => x.Id).FirstAsync(ct);
        if (proposal.SurveyId != survey) throw new ConflictException("Thông tin nông trại đã thay đổi. Vui lòng chỉnh sửa hồ sơ.");
        return (proposal, consultation);
    }
    private static void History(Consultation row, int? actor, ConsultationAction action, string note, DateTimeOffset now)
    {
        row.UpdatedAt = now;
        row.History.Add(new() { UserId = actor, Action = action, Notes = note, Status = row.Status, CreatedAt = now });
    }
}

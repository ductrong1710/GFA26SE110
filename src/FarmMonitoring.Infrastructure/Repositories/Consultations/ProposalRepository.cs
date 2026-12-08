using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class ProposalRepository(AppDbContext db) : IProposalRepository
{
    public async Task<PagedResult<ProposalSummary>> ListAsync(int consultationId, PageQuery query, CancellationToken ct)
    {
        var rows = db.DeviceProposals.AsNoTracking().Where(x => x.ConsultationId == consultationId);
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Revision).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ProposalSummary(x.Id, x.Revision, x.SurveyId, x.Status.ToString(), x.CreatedAt)).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }
    public Task<DeviceProposal?> GetAsync(int consultationId, int id, CancellationToken ct) =>
        db.DeviceProposals.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.ConsultationId == consultationId && x.Id == id, ct);

    public async Task<RentalDepositOverview?> GetDepositOverviewAsync(int proposalId, CancellationToken ct)
    {
        var hold = db.Set<RentalStockHold>().Where(x => x.DeviceProposalId == proposalId)
            .OrderBy(x => x.Status == RentalStockHoldStatus.Released).ThenByDescending(x => x.Id).Take(1);
        var data = await (from h in hold
            join d in db.Set<RentalDeposit>() on h.Id equals d.HoldId into deposits
            from deposit in deposits.DefaultIfEmpty()
            select new
            {
                h.Status,
                ConfigurationFailed = db.DeviceProposals.Any(x => x.Id == proposalId && x.DepositConfigurationFailedAt != null),
                Deposit = deposit,
                Payment = db.Set<PayOsTransaction>().Where(x => x.RentalStockHoldId == h.Id && x.PaymentType == "RENTAL_DEPOSIT")
                    .OrderByDescending(x => x.Id).Select(x => new { x.Status, x.PaymentLinkId, x.CheckoutUrl }).FirstOrDefault()
            }).SingleOrDefaultAsync(ct);
        if (data is null) return null;
        var paymentStatus = data.ConfigurationFailed ? "LINK_CREATION_FAILED" : data.Payment?.Status ?? "NOT_CREATED";
        if (data.Payment is { Status: "RECONCILIATION_REQUIRED", PaymentLinkId: null, CheckoutUrl: "" })
            paymentStatus = "LINK_UNCONFIRMED";
        return new(data.Status.ToString(), paymentStatus, data.Deposit?.RateBps, data.Deposit?.RentalVnd,
            data.Deposit?.CropFlexFeeVnd, data.Deposit?.DepositVnd, data.Deposit?.InitialPaymentVnd, data.Deposit?.RemainingVnd);
    }

    public async Task<RentalPaymentDetails> GetRentalPaymentDetailsAsync(int proposalId, CancellationToken ct)
    {
        var holds = await db.Set<RentalStockHold>().AsNoTracking().Where(x => x.DeviceProposalId == proposalId)
            .OrderByDescending(x => x.Id).Select(x => new RentalHoldDetail(x.Id, x.Status.ToString(), x.CreatedAt,
                x.ExpiresAt, x.ConfirmedAt, x.ReleasedAt, x.ReleaseReason, x.Lines.OrderBy(line => line.InventoryDeviceTypeId)
                    .Select(line => new RentalHoldItem(line.InventoryDeviceTypeId, line.Sku, line.Quantity)).ToArray()))
            .ToArrayAsync(ct);
        var current = holds.FirstOrDefault(x => x.Status != nameof(RentalStockHoldStatus.Released));
        var orders = await db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.RentalProposalId == proposalId && x.PaymentType == "RENTAL_DEPOSIT")
            .OrderByDescending(x => x.Id).ToArrayAsync(ct);
        var order = current is null ? null : orders.FirstOrDefault(x => x.RentalStockHoldId == current.Id);
        var blocked = await ConsultationRepository.SupersededPayments(db).AnyAsync(x =>
            x.RentalProposal!.ConsultationId == db.DeviceProposals.Where(p => p.Id == proposalId).Select(p => p.ConsultationId).First(), ct);
        var checkout = !blocked && current?.Status == nameof(RentalStockHoldStatus.Temporary) &&
            order is { Status: "PENDING", PaymentLinkId: not null, CheckoutUrl.Length: > 0 } && order.ExpiresAt > DateTimeOffset.UtcNow
            ? new PayOsCheckout(order.OrderCode, order.PaymentLinkId, order.CheckoutUrl, order.QrCode ?? "", order.Status, order.ExpiresAt)
            : null;
        return new(await GetDepositOverviewAsync(proposalId, ct), current?.Id, checkout, holds,
            orders.Select(x => new RentalPaymentHistory(x.RentalStockHoldId, x.OrderCode, x.AmountVnd, x.Status,
                x.CreatedAt, x.ExpiresAt, x.PaidAt, x.VerifiedAt)).ToArray(), BlockedByPriorPayment: blocked);
    }

    public async Task CreateAsync(DeviceProposal proposal, int expectedRevision, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var consultation = await LockWorkAsync(proposal.ConsultationId, proposal.CreatedByUserId, false, ct);
        var report = await db.Set<OnlineConsultationReport>()
            .Where(row => row.ConsultationId == proposal.ConsultationId)
            .OrderByDescending(row => row.Revision).FirstOrDefaultAsync(ct);
        if ((report is not null && ConsultationRepository.ReadContent(report).RentalPlanVersion > 0) ||
            await db.DeviceProposals.AnyAsync(x => x.ConsultationId == proposal.ConsultationId && x.SourceReportId != null, ct))
            throw new ConflictException("Phương án thuê đã được chốt từ báo cáo được duyệt.");
        var latest = await db.DeviceProposals.Where(x => x.ConsultationId == proposal.ConsultationId).MaxAsync(x => (int?)x.Revision, ct) ?? 0;
        if (latest != expectedRevision) throw new ConflictException("Đề xuất đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
        if (await db.DeviceProposals.AnyAsync(x => x.ConsultationId == proposal.ConsultationId && x.Status == ProposalStatus.WAITING_ADMIN, ct))
            throw new ConflictException("Chờ quản trị viên duyệt hoặc trả hồ sơ trước khi chỉnh sửa.");
        if (await db.InstallationRequests.AnyAsync(x => x.Proposal.ConsultationId == proposal.ConsultationId && x.Status != InstallationRequestStatus.RETURNED, ct))
            throw new ConflictException("Hồ sơ lắp đặt đã được gửi.");
        var survey = await db.FarmSurveys.Include(x => x.Zones).SingleOrDefaultAsync(x => x.Id == proposal.SurveyId && x.ConsultationId == proposal.ConsultationId, ct)
            ?? throw new BusinessRuleException("Chọn khảo sát thuộc yêu cầu tư vấn này.");
        if (proposal.Lines.Any(x => !survey.Zones.Any(z => z.Id == x.SurveyZoneId))) throw new BusinessRuleException("Mỗi dòng đề xuất phải tham chiếu một khu vực trong khảo sát đã chọn.");
        proposal.Revision = latest + 1;
        foreach (var line in proposal.Lines)
        {
            if (line.PublicContentId is not int contentId) throw new BusinessRuleException("Chọn sản phẩm cho thuê đã công bố cho từng dòng.");
            var price = await db.PublicContent.AsNoTracking().SingleOrDefaultAsync(x => x.Id == contentId && x.Published && x.Available && x.AllowRental && x.Kind == PublicContentKind.DEVICE && x.EstimatedMonthlyRentVnd > 0, ct)
                ?? throw new BusinessRuleException("Sản phẩm cho thuê phải có giá thuê tháng đã công bố.");
            line.PriceRevision = price.Revision; line.MonthlyRentVnd = price.EstimatedMonthlyRentVnd; line.ProductName = price.Title;
        }
        db.DeviceProposals.Add(proposal);
        History(consultation, proposal.CreatedByUserId, ConsultationAction.PROPOSAL_CREATED, $"Đã ghi nhận đề xuất phiên bản {proposal.Revision}.", proposal.CreatedAt);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    public async Task ConfirmAsync(int consultationId, int id, int actorId, bool deposit, string note, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var consultation = await LockWorkAsync(consultationId, actorId, deposit, ct);
        var proposal = await CurrentAsync(consultationId, id, ct);
        if (proposal.SourceReportId != null)
            throw new ConflictException("Phương án từ báo cáo đã duyệt đang chờ quy trình đặt cọc.");
        if (proposal.Status != (deposit ? ProposalStatus.PLAN_CONFIRMED : ProposalStatus.DRAFT))
            throw new ConflictException(deposit ? "Xác nhận phương án với khách hàng trước khi ghi nhận đặt cọc." : "Phương án đã được xác nhận.");
        if (deposit) { proposal.DepositConfirmedByUserId = actorId; proposal.DepositConfirmedAt = now; proposal.DepositConfirmationNote = note; proposal.Status = ProposalStatus.DEPOSIT_CONFIRMED; }
        else { proposal.PlanConfirmedByUserId = actorId; proposal.PlanConfirmedAt = now; proposal.PlanConfirmationNote = note; proposal.Status = ProposalStatus.PLAN_CONFIRMED; }
        History(consultation, actorId, deposit ? ConsultationAction.DEPOSIT_CONFIRMED : ConsultationAction.PLAN_CONFIRMED, $"Đề xuất #{id}: {note}", now);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    private async Task<Consultation> LockWorkAsync(int id, int actorId, bool allowAdmin, CancellationToken ct)
    {
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR UPDATE").SingleOrDefaultAsync(ct);
        var roles = await db.UserRoles.Where(x => x.UserId == actorId).Select(x => x.Role.Name).ToArrayAsync(ct);
        if (user is not { IsActive: true } || !(roles.Contains(RoleNames.FarmEngineer) || allowAdmin && roles.Contains(RoleNames.FarmAdministrator)))
            throw new AccessDeniedException("Bạn không có quyền truy cập.");
        var row = await db.Consultations.FromSqlInterpolated($"SELECT * FROM consultations WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu tư vấn.");
        if (!(allowAdmin && roles.Contains(RoleNames.FarmAdministrator)) && row.EngineerId != actorId) throw new AccessDeniedException("Chỉ kỹ sư được phân công mới được thực hiện thao tác này.");
        if (row.Status != ConsultationStatus.IN_PROGRESS) throw new ConflictException("Yêu cầu tư vấn không ở trạng thái đang xử lý.");
        if (await db.Set<CropConversion>().AnyAsync(x => x.ConsultationId == id, ct))
            throw new ConflictException("Yêu cầu chuyển đổi cây trồng sử dụng phương án riêng.");
        return row;
    }
    private async Task<DeviceProposal> CurrentAsync(int consultationId, int id, CancellationToken ct)
    {
        var proposal = await db.DeviceProposals.SingleOrDefaultAsync(x => x.Id == id && x.ConsultationId == consultationId, ct)
            ?? throw new NotFoundException("Không tìm thấy đề xuất.");
        if (await db.DeviceProposals.AnyAsync(x => x.ConsultationId == consultationId && x.Revision > proposal.Revision, ct))
            throw new ConflictException("Chỉ được xác nhận hoặc gửi phiên bản đề xuất mới nhất.");
        var latestSurvey = await db.FarmSurveys.Where(x => x.ConsultationId == consultationId).OrderByDescending(x => x.Revision).Select(x => x.Id).FirstAsync(ct);
        if (proposal.SurveyId != latestSurvey) throw new ConflictException("Khảo sát đã thay đổi. Lập đề xuất mới từ bản khảo sát mới nhất.");
        return proposal;
    }
    private static void History(Consultation row, int userId, ConsultationAction action, string note, DateTimeOffset now)
    {
        row.UpdatedAt = now;
        row.History.Add(new() { UserId = userId, Action = action, Notes = note, Status = row.Status, CreatedAt = now });
    }
}

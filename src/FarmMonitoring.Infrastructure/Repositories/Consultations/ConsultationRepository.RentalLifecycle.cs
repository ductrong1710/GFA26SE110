using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository
{
    private IQueryable<PayOsTransaction> RentalAttempts(int proposalId) =>
        db.Set<PayOsTransaction>().Where(row => row.PaymentType == "RENTAL_DEPOSIT" && row.RentalProposalId == proposalId);

    public Task<PayOsTransaction?> CurrentRentalAttemptAsync(int proposalId, CancellationToken ct) =>
        RentalAttempts(proposalId).AsNoTracking().Include(row => row.RentalProposal)
            .Where(row => db.Set<RentalStockHold>().Any(hold => hold.Id == row.RentalStockHoldId &&
                hold.Status != RentalStockHoldStatus.Released))
            .OrderByDescending(row => row.Id).FirstOrDefaultAsync(ct);

    public async Task<PayOsTransaction[]> RentalLifecycleAttemptsAsync(int consultationId, int proposalId, bool resume, CancellationToken ct, bool adjustment = false)
    {
        var proposal = await db.DeviceProposals.AsNoTracking().Include(row => row.Consultation)
            .SingleOrDefaultAsync(row => row.Id == proposalId && row.ConsultationId == consultationId, ct)
            ?? throw new NotFoundException("Không tìm thấy phương án thuê.");
        EnsureRentalLifecycle(proposal.Consultation, proposal, resume);
        if (adjustment) await EnsureAdjustmentAsync(proposal, ct);
        var attempts = await RentalAttempts(proposalId).AsNoTracking().OrderBy(row => row.Id).ToArrayAsync(ct);
        EnsureNoUnresolvedPayment(attempts, resume);
        return attempts;
    }

    public async Task ChangeRentalLifecycleAsync(int consultationId, int proposalId, int actor, string? cancellationReason,
        IReadOnlyDictionary<long, PayOsProviderStatus> verified, DateTimeOffset now, CancellationToken ct, string? adjustmentReason = null)
    {
        var resume = cancellationReason is null && adjustmentReason is null;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lead = await LockAsync(consultationId, ct);
        var proposal = await db.DeviceProposals.SingleOrDefaultAsync(
            row => row.Id == proposalId && row.ConsultationId == consultationId, ct)
            ?? throw new NotFoundException("Không tìm thấy phương án thuê.");
        EnsureRentalLifecycle(lead, proposal, resume);
        if (resume && await HasSupersededPaymentAsync(consultationId, ct))
            throw new ConflictException("Cần đối soát khoản thanh toán của phương án đã thay thế.");
        if (adjustmentReason is not null) await EnsureAdjustmentAsync(proposal, ct);
        var attempts = await RentalAttempts(proposalId).ToArrayAsync(ct);
        EnsureNoUnresolvedPayment(attempts, resume);
        if (attempts.Length != verified.Count || attempts.Any(row => !verified.TryGetValue(row.OrderCode, out var proof) ||
                !PayOsService.IsInactiveUnpaid(proof, row.OrderCode, row.PaymentLinkId, row.AmountVnd)))
            throw new ConflictException("Giao dịch đã thay đổi trong lúc đối soát. Vui lòng tải lại.");

        var holds = await db.Set<RentalStockHold>().Where(hold => hold.DeviceProposalId == proposalId)
            .OrderByDescending(hold => hold.Id).ToArrayAsync(ct);
        if (holds.Any(hold => hold.Status == RentalStockHoldStatus.Confirmed))
            throw new ConflictException("Không thể thay đổi phương án đã xác nhận giữ kho.");
        if (resume)
        {
            if (holds.Length == 0) throw new ConflictException("Phương án chưa có lượt giữ kho.");
            if (await db.Set<RentalDeposit>().AnyAsync(deposit => deposit.Hold.DeviceProposalId == proposalId && deposit.CropFlexFeeVnd > 0, ct))
                throw new ConflictException("CropFlex đã ngừng bán. Cần điều chỉnh phương án thuê trước khi tiếp tục.");
            var retained = holds.SingleOrDefault(hold => hold.Status == RentalStockHoldStatus.Temporary);
            if (retained is not null)
            {
                var lines = await db.Set<RentalStockHoldLine>().Where(row => row.HoldId == retained.Id).ToArrayAsync(ct);
                if (lines.Length == 0 || lines.Any(line => line.Quantity <= 0) ||
                    !await db.Set<RentalDeposit>().AnyAsync(row => row.HoldId == retained.Id, ct))
                    throw new ConflictException("Lượt giữ kho hiện tại không hợp lệ.");
                var ids = lines.Select(x => x.InventoryDeviceTypeId).Distinct().ToArray();
                var types = await RentalStock.LockTypesAsync(db, ids, ct);
                var balances = await RentalStock.Balances(db).Where(x => ids.Contains(x.TypeId)).ToArrayAsync(ct);
                foreach (var line in lines)
                {
                    var type = types.Single(x => x.Id == line.InventoryDeviceTypeId);
                    var shelf = type.Active ? await db.Set<InventoryDevice>().CountAsync(x =>
                        x.ProductId == type.Id && x.Status == InventoryDeviceStatus.Available, ct) : 0;
                    var other = Math.Max(0, balances.Single(x => x.TypeId == type.Id).Held - line.Quantity);
                    var available = Math.Max(0, shelf - other);
                    if (available < line.Quantity) throw RentalStock.Shortage(type.Title, type.Sku, line.Quantity, available);
                }
            }
            else
            {
                var original = await db.Set<RentalDeposit>().AsNoTracking().SingleAsync(row => row.HoldId == holds[0].Id, ct);
                var zones = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!, ReportJson)!;
                var hold = await RentalStock.HoldAsync(db, proposal, zones, now, ct, ReadApprovedFarmEquipment(proposal));
                if (proposal.ApprovedRentalFarmJson is not null) hold.ExpiresAt = now.Add(PayOsService.RentalLinkLifetime);
                db.Add(new RentalDeposit { Hold = hold, TermsVersionId = original.TermsVersionId,
                    PolicyVersionId = original.PolicyVersionId, RateBps = original.RateBps,
                    RentalVnd = original.RentalVnd, CropFlexFeeVnd = original.CropFlexFeeVnd, DepositVnd = original.DepositVnd,
                    InitialPaymentVnd = original.InitialPaymentVnd, RemainingVnd = original.RemainingVnd, CreatedAt = now });
            }
            proposal.Status = ProposalStatus.WAITING_DEPOSIT;
        }
        else
        {
            foreach (var hold in holds.Where(hold => hold.Status == RentalStockHoldStatus.Temporary))
            {
                hold.Status = RentalStockHoldStatus.Released;
                hold.ReleasedAt = now;
                hold.ReleaseReason = adjustmentReason is null ? cancellationReason : "Điều chỉnh phương án thuê.";
            }
            foreach (var row in attempts.Where(row => row.Status is not ("FAILED" or "EXPIRED" or "CANCELLED")))
            {
                row.Status = "CANCELLED";
                row.VerifiedAt = now;
            }
            if (adjustmentReason is null)
            {
                proposal.Status = ProposalStatus.CANCELLED;
                lead.Status = ConsultationStatus.CANCELLED;
            }
            else
            {
                await LoadProcessingHistoryAsync(lead, ct);
                var work = await db.Set<SiteVisitProposal>().Where(x => x.ConsultationId == consultationId)
                    .OrderByDescending(x => x.Revision).Select(x => x.WorkStatus).FirstOrDefaultAsync(ct);
                var waitingReturn = lead.ProcessingChannel == "ON_SITE" && work is ("WAITING_RETURN" or "RETURNING");
                proposal.Status = ProposalStatus.SUPERSEDED;
                db.Add(new RentalAdjustment { ConsultationId = consultationId, SourceProposalId = proposalId,
                    SourceReportId = proposal.SourceReportId!.Value, RequestedBy = actor, Reason = adjustmentReason,
                    RequestedAt = now, UpdatedAt = now, Status = waitingReturn
                        ? RentalAdjustmentStatus.WAITING_RETURN : RentalAdjustmentStatus.WAITING_ASSIGNMENT });
            }
            lead.UpdatedAt = now;
        }
        lead.History.Add(new() { Action = adjustmentReason is not null ? ConsultationAction.RENTAL_ADJUSTMENT_REQUESTED :
                resume ? ConsultationAction.RENTAL_RESUMED : ConsultationAction.RENTAL_CANCELLED,
            Status = lead.Status, UserId = actor, CreatedAt = now,
            Notes = adjustmentReason ?? (resume ? $"Tiếp tục phương án thuê #{proposal.Id}." : $"Hủy phương án thuê #{proposal.Id}: {cancellationReason}") });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<bool> CanRequestRentalAdjustmentAsync(int consultationId, int proposalId, CancellationToken ct)
    {
        var proposal = await db.DeviceProposals.AsNoTracking().Include(x => x.Consultation)
            .SingleOrDefaultAsync(x => x.Id == proposalId && x.ConsultationId == consultationId, ct);
        if (proposal is null) return false;
        try
        {
            EnsureRentalLifecycle(proposal.Consultation, proposal, false);
            await EnsureAdjustmentAsync(proposal, ct);
            EnsureNoUnresolvedPayment(await RentalAttempts(proposalId).AsNoTracking().ToArrayAsync(ct), false);
            return true;
        }
        catch (ConflictException) { return false; }
    }

    private async Task EnsureAdjustmentAsync(DeviceProposal proposal, CancellationToken ct)
    {
        var id = proposal.ConsultationId;
        if (await db.DeviceProposals.AnyAsync(x => x.ConsultationId == id && x.Revision > proposal.Revision, ct) ||
            !await db.Set<OnlineConsultationReport>().AnyAsync(x => x.Id == proposal.SourceReportId &&
                x.ConsultationId == id && x.Status == OnlineReportStatus.Approved, ct) ||
            await db.InstallationRequests.AnyAsync(x => x.Proposal.ConsultationId == id, ct) ||
            await db.Set<RentalStockHold>().AnyAsync(x => x.DeviceProposalId == proposal.Id && x.Status == RentalStockHoldStatus.Confirmed, ct) ||
            await db.Set<RentalAdjustment>().AnyAsync(x => x.ConsultationId == id && x.Status != RentalAdjustmentStatus.COMPLETED, ct) ||
            await db.Set<PayOsTransaction>().AnyAsync(x => x.RentalProposal != null && x.RentalProposal.ConsultationId == id &&
                (x.Status == "SUCCEEDED" || x.PaidAt != null), ct))
            throw new ConflictException("Hồ sơ không còn đủ điều kiện điều chỉnh phương án thuê.");
    }

    public Task<RentalAdjustmentView?> GetRentalAdjustmentAsync(int id, CancellationToken ct) =>
        (from adjustment in db.Set<RentalAdjustment>().AsNoTracking()
         join admin in db.Users on adjustment.RequestedBy equals admin.Id
         join report in db.Set<OnlineConsultationReport>() on adjustment.SourceReportId equals report.Id
         join engineer in db.Users on report.EngineerId equals engineer.Id
         where adjustment.ConsultationId == id && adjustment.Status != RentalAdjustmentStatus.COMPLETED
         select new RentalAdjustmentView(adjustment.Id, adjustment.SourceProposalId, adjustment.SourceReportId,
             adjustment.Reason, admin.FullName, adjustment.RequestedAt, adjustment.UpdatedAt, adjustment.Status.ToString(),
             adjustment.DraftReportId, engineer.Id, engineer.FullName))
        .SingleOrDefaultAsync(ct);

    private static void EnsureRentalLifecycle(Consultation lead, DeviceProposal proposal, bool resume)
    {
        if (lead.Status != ConsultationStatus.IN_PROGRESS || proposal.SourceReportId is null ||
            proposal.ApprovedRentalZonesJson is null || proposal.DepositConfirmedAt != null ||
            (resume ? proposal.Status != ProposalStatus.WAITING_CUSTOMER_RESPONSE :
                proposal.Status is not (ProposalStatus.WAITING_CUSTOMER_RESPONSE or ProposalStatus.WAITING_DEPOSIT)))
            throw new ConflictException("Trạng thái phương án thuê không cho phép thao tác này.");
    }

    private static void EnsureNoUnresolvedPayment(IEnumerable<PayOsTransaction> attempts, bool resume)
    {
        if (attempts.Any(row => row.PaidAt != null || row.Status is "SUCCEEDED" or "CREATING" ||
                row.Status == "RECONCILIATION_REQUIRED" && row.ProviderCode == "00" ||
                resume && row.Status is not ("FAILED" or "EXPIRED" or "CANCELLED")))
            throw new ConflictException("Có khoản đặt cọc đã thanh toán hoặc chưa đối soát xong.");
    }
}

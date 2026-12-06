using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class CropConversionRepository
{
    private static DateTimeOffset ExecutionDeadline(CropConversionPlanSnapshot plan)
    {
        var nextDay = plan.Input.CompletionDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var endOfCompletionDay = new DateTimeOffset(nextDay, TimeSpan.FromHours(7)).ToUniversalTime();
        return endOfCompletionDay < plan.ZoneEndsAt ? endOfCompletionDay : plan.ZoneEndsAt;
    }

    internal static DateTimeOffset ResultDeadline(DateTimeOffset now, DateTimeOffset termEnd) =>
        now.AddHours(48) < termEnd ? now.AddHours(48) : termEnd;

    private static CropConversionResultView? ResultView(CropConversion row)
    {
        if (row.ResultSnapshotJson is not { } json || row.ResultPublishedAt is not { } published || row.ResultHash is not { } hash)
            return null;
        var snapshot = JsonSerializer.Deserialize<CropConversionResultSnapshot>(json, Json)!;
        return new(snapshot.SettlementVersion ?? snapshot.EstimateVersion, hash, snapshot, published, row.CompletedAt, row.ResultAcceptedAt);
    }

    public async Task PublishResultAsync(int actor, int id, CropConversionResultInput input, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct)) throw AccessDeniedException.OutsideScope();
        if (input.Note?.Trim() is not { Length: > 0 and <= 2000 } note || note.Contains('\0'))
            throw new BusinessRuleException("Nhập kết quả thực hiện, tối đa 2.000 ký tự.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var row = await LockAsync(id, ct);
        var estimate = RequireEstimateVersion(await LatestEstimateAsync(id, ct), input.Version, input.Sha256);
        var prior = ResultView(row);
        if (prior?.Snapshot.EstimateVersion == estimate.Version && prior.Snapshot.Note == note &&
            row.Status is CropConversionStatus.AwaitingOwnerResult or CropConversionStatus.AwaitingPayment or CropConversionStatus.Completed &&
            prior.Version != input.ExpectedResultVersion) return;
        var now = clock.GetUtcNow();
        var term = await RequireTermAsync(row, now, ct);
        var plan = ReadEstimate(estimate).Plan;
        var expectedState = plan.RequiresFieldWork ? CropConversionStatus.AwaitingSettlement : CropConversionStatus.ReadyWithoutFieldWork;
        var canReissue = prior is not null && prior.Version == input.ExpectedResultVersion &&
            row.Status is CropConversionStatus.AwaitingOwnerResult or CropConversionStatus.AwaitingPayment &&
            !await OpenPayments(db, id).AnyAsync(ct);
        if (row.Status != expectedState && !canReissue || estimate.Status != CropConversionEstimateStatus.Accepted ||
            EndOfTerm(term) != plan.ZoneEndsAt || (row.ExecutionDeadlineAt ?? ExecutionDeadline(plan)) <= now)
            throw new ConflictException("Yêu cầu chưa đủ điều kiện chốt kết quả hoặc còn giao dịch cần đối soát.");
        var version = prior is null ? estimate.Version : checked(prior.Version + 1);
        CropConversionResultSnapshot result;
        if (plan.RequiresFieldWork)
            result = await BuildFieldSettlementAsync(row, estimate, term, plan, version, note, ct);
        else
        {
            if (plan.Items.Any(x => x.Action != CropConversionAction.Keep) || estimate.HoldId is not null)
                throw new ConflictException("Phương án có thay đổi thiết bị và cần công tác.");
            await RequireAllocationAsync(id, estimate.Version, plan.Price.Cost.SupportAmount, ct);
            result = new(estimate.Version, estimate.Sha256, row.PreviousCrop, row.RequestedCrop, note,
                plan.Price.Cost.CustomerPayable, plan.Price.Cost.SupportAmount, version, plan.Price);
        }
        row.ResultSnapshotJson = JsonSerializer.Serialize(result, Json);
        row.ResultHash = ZoneExpansionRepository.Hash(row.ResultSnapshotJson);
        row.ResultPublishedById = actor;
        row.ResultPublishedAt = now;
        row.ResultAcceptedAt = null;
        row.ExecutionDeadlineAt = ResultDeadline(now, EndOfTerm(term));
        row.Status = CropConversionStatus.AwaitingOwnerResult;
        var settlement = new CropConversionSettlement
        {
            ConversionId = id, EstimateId = estimate.Id, AcceptanceId = result.AcceptanceId, Version = version,
            SnapshotJson = row.ResultSnapshotJson, Sha256 = row.ResultHash,
            PublishedById = actor, PublishedAt = now
        };
        db.Add(settlement);
        if (prior is null && result.AcceptanceId is int acceptance && plan.Items.All(x => x.Action == CropConversionAction.Keep) &&
            result.Price == plan.Price)
        {
            var ownerAcceptance = await db.Set<InstallationAcceptance>().SingleAsync(x => x.Id == acceptance, ct);
            RecordConsent(row, settlement, row.OwnerId, ownerAcceptance.DecidedAt!.Value, ownerAcceptance.ConfirmationText!);
            if (result.CustomerPayableVnd > 0) row.Status = CropConversionStatus.AwaitingPayment;
            else await CompleteResultAsync(db, row, ResultView(row)!, now, ct, settlement);
        }
        await WorkflowNotifications.AddWebForUserAsync(db, row.OwnerId, "Có kết quả chuyển đổi cây trồng",
            $"Mở yêu cầu chuyển đổi #{id} để xác nhận kết quả.", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ConfirmResultAsync(int actor, int id, CropConversionEstimateConsent input, CancellationToken ct)
    {
        if (!input.Agreed) throw new BusinessRuleException("Vui lòng xác nhận kết quả chuyển đổi cây trồng.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var row = await LockAsync(id, ct);
        if (!await OwnerCanAccessAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        var result = ResultView(row);
        if (result is null || result.Version != input.Version || result.Sha256 != input.Sha256 ||
            ZoneExpansionRepository.Hash(row.ResultSnapshotJson!) != result.Sha256)
            throw new ConflictException("Kết quả chuyển đổi đã thay đổi. Vui lòng tải lại.");
        if (row.Status == CropConversionStatus.Completed && row.CompletedById == actor) return;
        if (row.Status == CropConversionStatus.AwaitingPayment && row.ResultAcceptedAt is not null) return;

        var now = clock.GetUtcNow();
        var term = await RequireTermAsync(row, now, ct);
        var estimate = RequireEstimateVersion(await LatestEstimateAsync(id, ct), result.Snapshot.EstimateVersion, result.Snapshot.EstimateHash);
        var plan = ReadEstimate(estimate).Plan;
        if (row.Status != CropConversionStatus.AwaitingOwnerResult || row.ExecutionDeadlineAt is not { } deadline || deadline <= now ||
            estimate.Status != CropConversionEstimateStatus.Accepted || estimate.AcceptedById != actor ||
            EndOfTerm(term) != plan.ZoneEndsAt || plan.RequiresFieldWork != result.Snapshot.AcceptanceId.HasValue ||
            !plan.RequiresFieldWork && (estimate.HoldId is not null ||
                result.Snapshot.CustomerPayableVnd != plan.Price.Cost.CustomerPayable ||
                result.Snapshot.SupportUsedVnd != plan.Price.Cost.SupportAmount))
            throw new ConflictException("Kết quả không còn đủ điều kiện hoàn tất.");
        await CropConversionInstallation.RequireZoneEquipmentAsync(db, row.ZoneId,
            CropConversionInstallation.AffectedSetups(plan.Items), now, ct);

        var settlement = await db.Set<CropConversionSettlement>().SingleOrDefaultAsync(x => x.ConversionId == id && x.Version == result.Version, ct);
        if (result.Snapshot.SettlementVersion.HasValue && settlement?.Sha256 != result.Sha256)
            throw new ConflictException("Không tìm thấy bản quyết toán đã công bố.");
        RecordConsent(row, settlement, actor, now, "Tôi đã xem kết quả, phạm vi thiết bị và số tiền quyết toán, và đồng ý với bản xác nhận này.");
        if (result.Snapshot.CustomerPayableVnd > 0)
            row.Status = CropConversionStatus.AwaitingPayment;
        else
            await CompleteResultAsync(db, row, result, now, ct, settlement);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void RecordConsent(CropConversion row, CropConversionSettlement? settlement, int actor, DateTimeOffset acceptedAt, string consent)
    {
        row.ResultAcceptedAt = acceptedAt;
        if (settlement is null) return;
        settlement.AcceptedAt = acceptedAt;
        settlement.AcceptedById = actor;
        settlement.Consent = consent;
    }

    private static async Task CompleteResultAsync(AppDbContext db, CropConversion row, CropConversionResultView result,
        DateTimeOffset now, CancellationToken ct, CropConversionSettlement? settlement = null)
    {
        settlement ??= await db.Set<CropConversionSettlement>().SingleOrDefaultAsync(x => x.ConversionId == row.Id && x.Version == result.Version, ct);
        if (result.Snapshot.JobId.HasValue)
            await ApplyFieldSettlementAsync(db, row, result, now, ct);
        row.Status = CropConversionStatus.Completed;
        row.CompletedAt = now;
        row.CompletedById = row.OwnerId;
        row.ExecutionDeadlineAt = null;
        row.ExecutionIssue = null;
        row.Consultation.Status = ConsultationStatus.COMPLETED;
        row.Consultation.UpdatedAt = now;
        await ConsumeAllocationAsync(db, row, result.Snapshot.EstimateVersion, result.Snapshot.SupportUsedVnd, now, ct);
        if (settlement is not null)
            await SaveSettlementPdfAsync(db, row, settlement, result.Snapshot, now, ct);
        await NotifyDeadlineAsync(db, row, "Đã hoàn tất chuyển đổi cây trồng", now, ct);
    }

    private Task NotifyDeadlineAsync(CropConversion row, string subject, DateTimeOffset now, CancellationToken ct) =>
        NotifyDeadlineAsync(db, row, subject, now, ct);

    private static async Task NotifyDeadlineAsync(AppDbContext db, CropConversion row, string subject, DateTimeOffset now, CancellationToken ct)
    {
        var message = $"Mở yêu cầu chuyển đổi #{row.Id} để xem trạng thái.";
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, subject, message, now, ct);
        await WorkflowNotifications.AddWebForUserAsync(db, row.OwnerId, subject, message, now, ct);
    }
}

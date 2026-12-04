using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class CropConversionRepository
{
    private static CropConversionEstimate RequireEstimateVersion(CropConversionEstimate? estimate, int version, string? hash)
    {
        if (estimate is null || estimate.Version != version || estimate.Sha256 != hash ||
            ZoneExpansionRepository.Hash(estimate.SnapshotJson) != estimate.Sha256)
            throw new ConflictException("Báo giá đã thay đổi. Vui lòng tải lại.");
        return estimate;
    }

    private static void SetResponse(CropConversionEstimate estimate, int actor, CropConversionResponseAction action,
        string? note, DateTimeOffset now)
    {
        estimate.ResponseAction = action;
        estimate.ResponseById = actor;
        estimate.ResponseAt = now;
        estimate.ResponseNote = note;
    }

    public async Task DeclineEstimateAsync(int actor, int id, CropConversionEstimateDecline input, CancellationToken ct)
    {
        if (input.Category is not ("NO_DEMAND" or "COST" or "EQUIPMENT" or "OTHER") ||
            input.Reason?.Trim() is not { Length: > 0 and <= 2000 } reason || reason.Contains('\0'))
            throw new BusinessRuleException("Chọn nhóm lý do và nhập giải thích chi tiết, tối đa 2.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        if (!await OwnerCanAccessAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        var estimate = RequireEstimateVersion(await LatestEstimateAsync(id, ct), input.Version, input.Sha256);
        var now = clock.GetUtcNow();
        if (estimate is { Status: CropConversionEstimateStatus.Declined, DeclinedById: var owner } &&
            owner == actor && estimate.DeclineCategory == input.Category && estimate.CloseReason == reason)
            return;
        if (row.Status != CropConversionStatus.EstimateOffered || estimate.Status != CropConversionEstimateStatus.Offered || estimate.ExpiresAt <= now)
            throw new ConflictException("Báo giá đã hết hiệu lực hoặc đã được xử lý.");
        await CloseEstimateAsync(row, estimate, CropConversionEstimateStatus.Declined, reason, now, ct);
        estimate.DeclinedById = actor;
        estimate.DeclineCategory = input.Category;
        row.Status = CropConversionStatus.EstimateDeclined;
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Khách hàng đã từ chối báo giá chuyển đổi",
            $"Mở yêu cầu chuyển đổi #{id} để xem phản hồi báo giá phiên bản {estimate.Version}.", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task LockConsultationAsync(CropConversion row, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM consultations WHERE id = {row.ConsultationId} FOR UPDATE", ct);
        await db.Entry(row.Consultation).ReloadAsync(ct);
    }

    public async Task RequestReconsultationAsync(int actor, int id, CropConversionReconsultation input, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct)) throw AccessDeniedException.OutsideScope();
        if (input.Note?.Trim() is not { Length: > 0 and <= 2000 } note || note.Contains('\0'))
            throw new BusinessRuleException("Nhập nội dung cần tư vấn lại, tối đa 2.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        var estimate = await LatestEstimateAsync(id, ct);
        if (row.Status != CropConversionStatus.EstimateDeclined || estimate is not { Status: CropConversionEstimateStatus.Declined, ResponseAction: null } ||
            estimate.Version != input.Version)
            throw new ConflictException("Báo giá không còn chờ xử lý phản hồi.");
        await LockConsultationAsync(row, ct);
        var now = clock.GetUtcNow();
        await RequireTermAsync(row, now, ct);
        await RequireApprovedSurveyAsync(row, ct);
        if (await db.Set<SiteVisitProposal>().AnyAsync(x => x.ConsultationId == row.ConsultationId &&
            (x.WorkStatus == "TRAVELING" || x.WorkStatus == "SURVEYING" || x.WorkStatus == "WAITING_RETURN" || x.WorkStatus == "RETURNING"), ct))
            throw new ConflictException("Chờ chuyến khảo sát hoàn thành trước khi phân công tư vấn lại.");
        estimate.PreferredEngineerId = await db.Set<CropConversionPlan>().Where(x => x.Id == estimate.PlanId).Select(x => x.AuthorId).SingleAsync(ct);
        SetResponse(estimate, actor, CropConversionResponseAction.Reconsult, note, now);
        row.Status = CropConversionStatus.Reconsulting;
        row.Consultation.EngineerId = null;
        row.Consultation.Status = ConsultationStatus.NEEDS_REASSIGNMENT;
        row.Consultation.UpdatedAt = now;
        row.Consultation.History.Add(new ConsultationHistory { Action = ConsultationAction.CROP_RECONSULTATION_REQUESTED,
            Status = row.Consultation.Status, UserId = actor, Notes = note, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}

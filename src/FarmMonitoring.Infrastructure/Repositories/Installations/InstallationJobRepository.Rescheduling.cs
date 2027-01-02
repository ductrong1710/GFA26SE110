using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationJobRepository
{
    public async Task<Mf01SchedulePlan?> ChangeTimeAsync(int id, int actor, Mf01ScheduleChange change, bool preview,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR NO KEY UPDATE").LoadAsync(ct);
        var job = await LockAsync(id, ct);
        if (job.TechnicianId != actor || !(await RolesAsync(actor, ct)).Contains(RoleNames.Technician))
            throw AccessDeniedException.OutsideScope();
        await Mf01Journal.CheckAsync(db, "installation", id, job.Revision, change, preview, ct);
        var request = await db.InstallationRequests.AsNoTracking().SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        if (job.Status == InstallationJobStatus.WAITING_SUPPLEMENT && request.CropConversionEstimateId is null)
        {
            var report = await db.InstallationReports.Where(r => r.JobId == id).OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct);
            var snapshot = report?.FieldSnapshotJson is { } json
                ? JsonSerializer.Deserialize<InstallationFieldRepository.ReportSnapshot>(json, TripJson) : null;
            if (report?.Approved == true && snapshot?.ReturnPlan is { } pending && snapshot.ReturnCondition == "needsScheduling")
            {
                if (!change.Agreed || change.AppointmentAt is not { } targetAppointment)
                    throw new ConflictException("Cần thống nhất lịch quay lại mới với khách.");
                var previousTrip = await db.Set<InstallationTrip>().Where(t => t.JobId == id)
                    .OrderByDescending(t => t.Number).FirstAsync(ct);
                if (previousTrip.ReturnedAt is null) throw new ConflictException("Cần xác nhận đã về trụ sở.");
                var revised = Mf01Calendar.Move(pending, targetAppointment, clock.GetUtcNow(), change);
                if (TechnicianCalendar.FieldDayStart(revised.EarliestDepartureAt) <= TechnicianCalendar.FieldDayStart(previousTrip.ReturnedAt.Value))
                    throw new ConflictException("Không được công tác hai lần trong cùng ngày.");
                await ValidateTimeScopeAsync(db, request, revised, clock.GetUtcNow(), ct);
                await Mf01Calendar.EnsureFreeAsync(db, actor, revised.EarliestDepartureAt, revised.ExpectedReturnAt,
                    id, null, ct, clock.GetUtcNow(), true, revised.AppointmentAt);
                if (preview) return Mf01Calendar.View(revised, job.Revision + 1);
                report.FieldSnapshotJson = JsonSerializer.Serialize(snapshot with { ReturnPlan = revised,
                    ReturnCondition = "waitingStock", ReturnReason = null }, TripJson);
                job.Revision++;
                await Mf01Journal.ContactAsync(db, "installation", id, job.Revision, previousTrip.Id, actor,
                    pending.AppointmentAt, change, clock.GetUtcNow(), ct, awaitingStock: true);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Mf01Calendar.View(revised, job.Revision);
            }
        }
        if (request.CropConversionEstimateId.HasValue || request.Status != InstallationRequestStatus.APPROVED ||
            job.Status.CurrentStatus() is not (InstallationJobStatus.ACCEPTED or InstallationJobStatus.STOCK_REVIEW or
                InstallationJobStatus.READY_TO_TRAVEL) || job.TripPlanJson == null)
            throw new ConflictException("Cần tiếp nhận nhiệm vụ lắp đặt có kế hoạch và chưa xuất phát.");
        var trip = await PendingTripAsync(job, ct);
        var previous = job.ScheduledAt;
        var now = clock.GetUtcNow();
        InstallationTripPlan? next = null;
        if (change.AppointmentAt is { } target)
        {
            var saved = JsonSerializer.Deserialize<InstallationTripPlan>(trip?.PlanJson ?? job.TripPlanJson, TripJson)!;
            if (saved.AppointmentAt.UtcTicks / TimeSpan.TicksPerMicrosecond != previous.UtcTicks / TimeSpan.TicksPerMicrosecond)
                throw new ConflictException("Kế hoạch và giờ hẹn không khớp.");
            next = Mf01Calendar.Move(saved, target, now, change);
            await ValidateTimeScopeAsync(db, request, next, now, ct);
            await Mf01Calendar.EnsureFreeAsync(db, actor, next.EarliestDepartureAt, next.ExpectedReturnAt,
                id, null, ct, now, true, next.AppointmentAt, replan: true);
            now = clock.GetUtcNow();
            if (next.EarliestDepartureAt <= now) throw new ConflictException("Giờ chuẩn bị đã qua.");
            if (preview) return Mf01Calendar.View(next, job.Revision + 1);
            job.ScheduledAt = next.AppointmentAt;
            job.ScheduledEndAt = next.ExpectedCompletionAt;
            job.TripStartAt = next.EarliestDepartureAt;
            job.TripEndAt = next.ExpectedReturnAt;
            job.TripPlanJson = JsonSerializer.Serialize(next, TripJson);
            if (trip != null) trip.PlanJson = job.TripPlanJson;
        }
        job.Revision++;
        await Mf01Journal.ContactAsync(db, "installation", id, job.Revision, trip?.Id, actor, previous, change, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return next == null ? null : Mf01Calendar.View(next, job.Revision);
    }

    private async Task<InstallationTrip?> PendingTripAsync(InstallationJob job, CancellationToken ct)
    {
        var trip = await db.Set<InstallationTrip>().Where(t => t.JobId == job.Id)
            .OrderByDescending(t => t.Number).FirstOrDefaultAsync(ct);
        if (trip != null && (trip.DepartedAt != null || trip.ReturnedAt != null || trip.TechnicianId != job.TechnicianId))
            throw new ConflictException("Chuyến đã xuất phát hoặc thay đổi nhân sự.");
        if (trip?.SupplementSourceReportId is int source && !await db.InstallationReports.AnyAsync(r =>
            r.Id == source && r.JobId == job.Id && r.FieldComplete == false && r.Approved == true, ct))
            throw new ConflictException("Báo cáo nguồn chuyến bổ sung không còn hợp lệ.");
        if (await db.Set<InstallationStockReport>().AnyAsync(r => r.JobId == job.Id && r.Status == InstallationStockReportStatus.PickupBlocked, ct))
            throw new ConflictException("Cần đối soát sự cố tại kho trước khi thay đổi lịch hoặc phân công.");
        return trip;
    }

    internal static async Task ValidateTimeScopeAsync(AppDbContext db, InstallationRequest request, InstallationTripPlan plan, DateTimeOffset now, CancellationToken ct)
    {
        if (request.RentalSupplementId is int supplement)
        {
            var (row, _) = await RentalSupplementInstallation.ReadyAsync(db, supplement, now, ct);
            if (plan.ExpectedCompletionAt >= row.RentalZone.EndsAt ||
                plan.ExpectedCompletionAt >= row.RentalZone.Rental.RentalContract!.EndAt)
                throw new ConflictException("Lịch vượt thời hạn thuê Zone. Hãy liên hệ khách về việc gia hạn.");
        }
        else if (await ZoneExpansionRepository.ForProposalAsync(db, request.ProposalId, ct) is { } expansion)
        {
            var current = await ZoneExpansionRepository.LockAsync(db, expansion.Id, ct);
            await ZoneExpansionRepository.RequireInstallationAsync(db, current, now, ct);
            if (plan.ExpectedCompletionAt >= ZoneExpansionRepository.RequireContract(current, now).EndAt)
                throw new ConflictException("Lịch vượt thời hạn hợp đồng chính. Hãy liên hệ khách về việc gia hạn.");
        }
        else
        {
            await ElectronicRentalFlow.RequireSignedAsync(db, request.Id, ct);
            if (!await db.Set<RentalStockHold>().AnyAsync(h => h.DeviceProposalId == request.ProposalId &&
                h.Status == RentalStockHoldStatus.Confirmed && h.ReleasedAt == null, ct))
                throw new ConflictException("Hồ sơ không còn lượt giữ kho hợp lệ.");
        }
    }

    private Task<Mf01ScheduleEvent?> LastTransferAsync(int id, CancellationToken ct) =>
        Mf01Journal.Events(db, "installation", id)
            .Where(e => e.Action == "REASSIGNED" || e.Action == "ACCEPTED")
            .OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);

    private async Task<InstallationTripPlan?> PrepareTransferAsync(InstallationJob job, InstallationRequest request,
        JobAssignmentRequest input, int admin, CancellationToken ct)
    {
        var previous = await LastTransferAsync(job.Id, ct);
        var continuing = previous is { Action: "REASSIGNED", ResumeStatus: not null };
        if (!continuing && job.Status.CurrentStatus() is not (InstallationJobStatus.ACCEPTED or
            InstallationJobStatus.STOCK_REVIEW or InstallationJobStatus.READY_TO_TRAVEL)) return null;

        var trip = await PendingTripAsync(job, ct);
        var plan = JsonSerializer.Deserialize<InstallationTripPlan>(job.TripPlanJson!, TripJson)!;
        if (input.TechnicianId == job.TechnicianId && job.Status is not (InstallationJobStatus.DECLINED or
                InstallationJobStatus.ACCEPTANCE_EXPIRED) ||
            input.Note.Trim().Length > 1000 ||
            input.Trip is { } supplied && (supplied.OfficeCode != plan.OfficeCode ||
                supplied.PreparationMinutes != plan.PreparationMinutes || supplied.InstallationMinutes != plan.InstallationMinutes))
            throw new ConflictException("Chọn KTV thay thế và giữ nguyên kế hoạch. Đổi giờ riêng sau khi khách đồng ý.");
        var now = clock.GetUtcNow();
        if (input.ScheduledAt.UtcTicks / TimeSpan.TicksPerMicrosecond != job.ScheduledAt.UtcTicks / TimeSpan.TicksPerMicrosecond)
        {
            if (plan.EarliestDepartureAt > now || !input.CustomerAgreedToNewTime)
                throw new ConflictException("Giữ giờ hẹn còn khả thi. Nếu đã quá giờ chuẩn bị, cần khách đồng ý lịch mới.");
            plan = Mf01Calendar.Move(plan, input.ScheduledAt, now);
            if (input.ReplacementPreparationMinutes != null)
                throw new ConflictException("Lập đủ kế hoạch khi đổi cả ngày hẹn và KTV.");
        }
        else
        {
            var start = await new Mf01ScheduleRepository(db, clock).ReplacementStartAsync("installation", job.Id,
                plan.LatestDepartureAt, plan.LatestDepartureAt.AddMinutes(-plan.PreparationMinutes),
                input.ReplacementPreparationMinutes, ct);
            plan = plan with { EarliestDepartureAt = start };
        }
        if (trip != null) trip.PlanJson = JsonSerializer.Serialize(plan, TripJson);
        await ValidateTimeScopeAsync(db, request, plan, now, ct);
        var issued = await db.Set<InstallationStockSerial>().AnyAsync(s => s.Report.JobId == job.Id &&
            s.Report.Status == InstallationStockReportStatus.Approved && s.ReleasedAt == null &&
            s.Device.Status == InventoryDeviceStatus.Issued, ct);
        if (job.Status.CurrentStatus() == InstallationJobStatus.READY_TO_TRAVEL && !issued)
            throw new ConflictException("Cần đối soát thiết bị trước khi chuyển phân công.");
        var responsible = continuing ? previous!.ResponsibleId : issued ? job.TechnicianId : (int?)null;
        db.Add(new Mf01ScheduleEvent
        {
            Kind = "installation", ResourceId = job.Id, TripId = trip?.Id, Revision = job.Revision + 1,
            Action = "REASSIGNED", At = now, ActorId = admin, PreviousEmployeeId = job.TechnicianId,
            EmployeeId = input.TechnicianId, PreviousAt = job.ScheduledAt, AppointmentAt = plan.AppointmentAt,
            ResumeStatus = continuing ? previous!.ResumeStatus : job.Status.CurrentStatus().ToString(),
            ResponsibleId = responsible, Note = Mf01ScheduleRepository.ReplacementNote(input.Note.Trim(), input.ReplacementPreparationMinutes)
        });
        if (trip != null) trip.TechnicianId = input.TechnicianId;
        return plan;
    }

    private async Task RecordTransferResponseAsync(InstallationJob job, string action, DateTimeOffset now,
        string? note, CancellationToken ct)
    {
        if (await LastTransferAsync(job.Id, ct) is not { Action: "REASSIGNED", ResumeStatus: { } resume } transfer ||
            transfer.EmployeeId != job.TechnicianId) return;
        var accepted = action == "ACCEPTED";
        if (accepted)
        {
            var request = await db.InstallationRequests.AsNoTracking().SingleAsync(r => r.Id == job.InstallationRequestId, ct);
            await ValidateTimeScopeAsync(db, request, JsonSerializer.Deserialize<InstallationTripPlan>(job.TripPlanJson!, TripJson)!, now, ct);
            if (clock.GetUtcNow() >= job.AcceptanceDeadlineAt) throw new ConflictException("Nhiệm vụ đã quá hạn tiếp nhận.");
            job.Status = Enum.Parse<InstallationJobStatus>(resume);
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "KTV đã tiếp nhận nhiệm vụ",
                $"KTV #{job.TechnicianId} tiếp nhận nhiệm vụ lắp đặt #{job.Id}.", now, ct);
        }
        db.Add(new Mf01ScheduleEvent
        {
            Kind = "installation", ResourceId = job.Id, TripId = transfer.TripId, Revision = job.Revision + 1,
            Action = action, At = now, ActorId = action == "EXPIRED" ? null : job.TechnicianId,
            PreviousEmployeeId = transfer.PreviousEmployeeId, EmployeeId = job.TechnicianId,
            PreviousAt = job.ScheduledAt, AppointmentAt = job.ScheduledAt, Note = note?.Trim(),
            ResponsibleId = accepted && transfer.ResponsibleId.HasValue ? job.TechnicianId : transfer.ResponsibleId
        });
    }
}

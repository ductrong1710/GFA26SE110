using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    public async Task<InstallationTripPlan> PreviewReturnPlanAsync(int jobId, int actor, FieldReturnPlanInput input,
        DateTimeOffset now, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, false, ct);
        if (!scope.Technician) throw AccessDeniedException.OutsideScope();
        if (scope.Crop is not null || scope.Expansion is not null || scope.Request.RentalSupplementId is not null ||
            scope.Job.Status is not (InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK))
            throw new ConflictException("Chỉ xem lịch bổ sung trong khi lập báo cáo lắp đặt MF01.");
        var trip = await LatestTripAsync(jobId, ct);
        return await PreviewReturnPlanCoreAsync(scope, trip, input.AppointmentAt, input.PreparationMinutes,
            input.InstallationMinutes, now, ct, false);
    }

    private async Task<InstallationTripPlan> PreviewReturnPlanCoreAsync(Scope scope, InstallationTrip trip,
        DateTimeOffset appointment, int preparation, int installation, DateTimeOffset now, CancellationToken ct, bool write)
    {
        var previous = Read<InstallationTripPlan>(trip.PlanJson);
        var next = await jobs.PreviewTripForFieldWorkAsync(scope.Request.Id,
            new InstallationTripRequest(previous.OfficeCode, appointment, preparation, installation), now, ct);
        var expectedReturn = trip.ReturnedAt ?? previous.ExpectedReturnAt;
        if (trip.ReturnedAt is null && now.AddSeconds(previous.ReturnSeconds) > expectedReturn)
            expectedReturn = now.AddSeconds(previous.ReturnSeconds);
        if (next.EarliestDepartureAt <= now ||
            TechnicianCalendar.FieldDayStart(next.EarliestDepartureAt) <= TechnicianCalendar.FieldDayStart(expectedReturn))
            throw new ConflictException("Chuyến quay lại phải bắt đầu sau ngày dự kiến về trụ sở của chuyến hiện tại.");
        if (write) await TechnicianCalendar.LockEmployeeAsync(db, scope.Job.TechnicianId, ct);
        if (await Mf01Calendar.ConflictAsync(db, scope.Job.TechnicianId, next.EarliestDepartureAt, next.ExpectedReturnAt,
            scope.Job.Id, null, ct, now, true, fieldAppointment: next.AppointmentAt) is { } reason)
            throw new ConflictException(reason);
        return next;
    }

    private const string SuggestionReady = "suggested";
    private const string SuggestionNeedsScheduling = "needsScheduling";

    public async Task<FieldReturnVisitSuggestion> ReturnVisitSuggestionAsync(int jobId, int actor,
        DateTimeOffset now, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, false, ct);
        var current = await db.InstallationReports.AsNoTracking().Where(r => r.JobId == jobId && r.FieldTripId != null)
            .OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct);
        if (Snapshot(current?.FieldSnapshotJson) is { ReturnPlan: { } automatic } state)
            return new FieldReturnVisitSuggestion(state.ReturnCondition ?? "pendingReview", automatic.AppointmentAt, state.ReturnReason);
        if (scope.Job.Status != InstallationJobStatus.WAITING_SUPPLEMENT)
            return NeedsScheduling("Nhiệm vụ chưa ở trạng thái chờ lập chuyến bổ sung.");

        var trip = await Trips.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.Number)
            .FirstOrDefaultAsync(ct);
        if (trip is null)
            return NeedsScheduling("Chưa có chuyến thực tế để xác định lịch quay lại.");

        var report = await db.InstallationReports.AsNoTracking()
            .Where(x => x.JobId == jobId && x.FieldTripId == trip.Id)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (report is null || report.FieldComplete != false || report.Approved != true)
            return NeedsScheduling("Chưa có báo cáo chưa hoàn thành của chuyến hiện hành được Admin duyệt.");

        var snapshot = Snapshot(report.FieldSnapshotJson);
        if (snapshot is null)
            return NeedsScheduling("Báo cáo hiện hành thiếu snapshot để xác định phạm vi quay lại.");
        if (trip.ReturnedAt is null)
            return NeedsScheduling("KTV cần xác nhận chuyến hiện hành đã về HQ trước khi lập chuyến bổ sung.");
        if (report.ProposedReturnVisitAt is not { } appointment)
            return NeedsScheduling("Báo cáo đã duyệt chưa có giờ quay lại đã thống nhất.");
        if (appointment <= now)
            return NeedsScheduling("Giờ quay lại đã duyệt đã qua. Admin cần trả báo cáo để KTV thống nhất giờ mới.");

        if (await SupplementStockReasonAsync(jobId, scope.Request, snapshot.Shortages, ct) is { } stockReason)
            return NeedsScheduling(stockReason);

        InstallationTripPlan previousPlan;
        try
        {
            previousPlan = Read<InstallationTripPlan>(trip.PlanJson);
        }
        catch (JsonException)
        {
            return NeedsScheduling("Kế hoạch chuyến trước thiếu dữ liệu cơ sở hoặc thời lượng để tính tuyến.");
        }

        InstallationTripPlan plan;
        try
        {
            plan = await jobs.PreviewTripForFieldWorkAsync(scope.Job.InstallationRequestId,
                new InstallationTripRequest(previousPlan.OfficeCode, appointment, previousPlan.PreparationMinutes,
                    previousPlan.InstallationMinutes), now, ct);
        }
        catch (BusinessRuleException ex)
        {
            return NeedsScheduling(ex.Message);
        }
        catch (ConflictException ex)
        {
            return NeedsScheduling(ex.Message);
        }

        var calendarConflict = await Mf01Calendar.ConflictAsync(db, scope.Job.TechnicianId,
            plan.EarliestDepartureAt, plan.ExpectedReturnAt, jobId, null, ct, now, true,
            fieldAppointment: plan.AppointmentAt);
        return calendarConflict is null
            ? new FieldReturnVisitSuggestion(SuggestionReady, appointment, null)
            : NeedsScheduling(calendarConflict);
    }

    private async Task<string?> SupplementStockReasonAsync(int jobId, InstallationRequest request,
        FieldShortage[]? shortages, CancellationToken ct)
    {
        if (shortages is null)
        {
            var unreservedFault = await Faults.AsNoTracking().AnyAsync(x => x.ReplacementStockSerialId == null &&
                x.SupplementReservedAt == null && Trips.Any(t => t.Id == x.TripId && t.JobId == jobId), ct);
            return unreservedFault ? "Kho chưa giữ đủ thiết bị cho các lỗi chưa được thay trong báo cáo hiện hành." : null;
        }

        var requirements = shortages.Where(x => x.Missing > 0).ToArray();
        if (requirements.Length == 0) return null;
        if (request.ProposalId is not int proposalId)
            return "Báo cáo thiếu liên kết phương án đã duyệt để đối chiếu kho.";

        var hold = await db.Set<RentalStockHold>().AsNoTracking().Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.DeviceProposalId == proposalId && x.Status == RentalStockHoldStatus.Confirmed, ct);
        if (hold is null)
            return "Phương án chưa có lượt giữ kho đã xác nhận.";

        var stock = await db.Set<InstallationStockSerial>().AsNoTracking()
            .Where(x => x.Report.HoldId == hold.Id && x.ProposalLineId != null)
            .Select(x => new { x.Id, LineId = x.ProposalLineId!.Value, TypeId = x.Device.ProductId,
                x.ReleasedAt, x.FieldUnavailableAt })
            .ToArrayAsync(ct);
        var stockById = stock.ToDictionary(x => x.Id);
        var stockIds = stock.Select(x => x.Id).ToArray();
        var faultRows = await Faults.AsNoTracking().Where(x => x.ReplacementStockSerialId == null &&
                stockIds.Contains(x.StockSerialId))
            .Select(x => new { x.Id, x.StockSerialId, x.ProposalLineId, x.RentalSupplementLineId,
                x.CropConversionLineNo, x.SupplementReservedAt })
            .ToArrayAsync(ct);
        var faults = faultRows.Select(x => new
        {
            x.Id,
            TypeId = stockById[x.StockSerialId].TypeId,
            LineId = x.ProposalLineId ?? -(x.RentalSupplementLineId ?? x.CropConversionLineNo ?? 0),
            x.SupplementReservedAt
        }).ToArray();
        var faultsBySerial = faultRows.Select(x => x.StockSerialId).ToHashSet();
        var active = stock.Where(x => x.ReleasedAt is null && x.FieldUnavailableAt is null && !faultsBySerial.Contains(x.Id))
            .GroupBy(x => x.TypeId).ToDictionary(x => x.Key, x => x.Count());
        var balances = await RentalStock.Balances(db).ToDictionaryAsync(x => x.TypeId, x => x.Available, ct);

        foreach (var lines in requirements.GroupBy(x => x.TypeId))
        {
            var typeId = lines.Key;
            var main = lines.Sum(x => x.Missing);
            var lineIds = lines.Select(x => x.LineId).ToHashSet();
            var matchingFaults = faults.Where(x => x.TypeId == typeId && lineIds.Contains(x.LineId))
                .GroupBy(x => x.LineId).SelectMany(group => group.Take(lines.Single(x => x.LineId == group.Key).Missing))
                .ToArray();
            var matchingIds = matchingFaults.Select(x => x.Id).ToHashSet();
            var newlyReservedFaults = matchingFaults.Count(x => x.SupplementReservedAt is null);
            var untouchedFaults = faults.Count(x => x.TypeId == typeId && x.SupplementReservedAt is null &&
                !matchingIds.Contains(x.Id));
            var holdQuantity = hold.Lines.SingleOrDefault(x => x.InventoryDeviceTypeId == typeId)?.Quantity;
            if (holdQuantity is null)
                return $"Lượt giữ kho thiếu dòng cho SKU {lines.First().Sku ?? typeId.ToString()}. Admin cần kiểm tra phương án.";

            var extra = Math.Max(0, main + active.GetValueOrDefault(typeId) + untouchedFaults - holdQuantity.Value);
            var requiredFree = extra + newlyReservedFaults;
            var available = balances.GetValueOrDefault(typeId);
            if (requiredFree > available)
            {
                var requirement = lines.First();
                return RentalStock.Shortage(requirement.Name, requirement.Sku, requiredFree, available).Message;
            }
        }
        return null;
    }

    private static FieldReturnVisitSuggestion NeedsScheduling(string reason) =>
        new(SuggestionNeedsScheduling, null, reason);

    public async Task ReturnSupplementScheduleAsync(int jobId, int actor, FieldDecision input, DateTimeOffset now, CancellationToken ct)
    {
        if (input.Accept || input.Reason?.Trim() is not { Length: > 0 and <= 2000 } reason)
            throw new FluentValidation.ValidationException("Nhập lý do cần thống nhất lại lịch quay lại.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, true, input.ExpectedRevision);
        var trip = await LatestTripAsync(jobId, ct);
        var report = await db.InstallationReports.Where(x => x.JobId == jobId && x.FieldTripId == trip.Id)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (scope.Job.Status != InstallationJobStatus.WAITING_SUPPLEMENT || report?.Id != input.ReportId ||
            report.Approved != true || report.FieldComplete != false || Snapshot(report.FieldSnapshotJson)?.Shortages is null ||
            Snapshot(report.FieldSnapshotJson)?.ReturnPlan is not null)
            throw new ConflictException("Báo cáo này không còn chờ lập chuyến bổ sung.");
        var job = scope.Job;
        job.Status = InstallationJobStatus.REWORK;
        job.Revision++;
        job.History.Add(new InstallationJobHistory { UserId = actor, TechnicianId = job.TechnicianId,
            Action = InstallationJobAction.RETURNED, CreatedAt = now, ScheduledAt = job.ScheduledAt,
            ScheduledEndAt = job.ScheduledEndAt, Note = reason });
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Cần xác nhận lại lịch lắp đặt bổ sung", reason, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task RequestSupplementsAsync(int jobId, DateTimeOffset now, CancellationToken ct)
    {
        var pending = await (from fault in Faults
                             join serial in db.Set<InstallationStockSerial>() on fault.StockSerialId equals serial.Id
                             where serial.Report.JobId == jobId && fault.ReplacementStockSerialId == null
                             select new { Fault = fault, serial.Device.ProductId }).ToArrayAsync(ct);
        var types = pending.Select(x => x.ProductId).Distinct().ToArray();
        if (types.Length == 0) return;
        await RentalStock.LockTypesAsync(db, types, ct);
        foreach (var row in pending) row.Fault.SupplementRequestedAt ??= now;
        await db.SaveChangesAsync(ct);
        await RentalStock.GrantInstallationSupplementsAsync(db, types, now, ct);
    }

    public async Task ScheduleAsync(int jobId, int actor, FieldSchedule input, DateTimeOffset now, CancellationToken ct)
    {
        var preview = await ScopeAsync(jobId, actor, false, ct);
        Require(preview, true, input.ExpectedRevision);
        var plan = await jobs.PreviewTripAsync(preview.Job.InstallationRequestId, actor, input.Trip, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var technician = preview.Job.TechnicianId;
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id IN ({technician}, {actor}) ORDER BY id FOR NO KEY UPDATE").LoadAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, true, input.ExpectedRevision);
        var job = scope.Job;
        var last = await LatestTripAsync(jobId, ct);
        if (job.Status != InstallationJobStatus.WAITING_SUPPLEMENT || last.ReturnedAt is null || plan.EarliestDepartureAt <= now)
            throw new ConflictException("Cần báo cáo chưa hoàn thành đã xác nhận, chuyến trước đã về và lịch hẹn mới còn hiệu lực.");
        var approved = await db.InstallationReports.Where(x => x.FieldTripId == last.Id && x.JobId == jobId && x.Approved == true && x.FieldComplete == false)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (Snapshot(approved?.FieldSnapshotJson)?.ReturnPlan is not null)
            throw new ConflictException("Lịch bổ sung được hệ thống tự động xử lý.");
        var scopeRows = Snapshot(approved?.FieldSnapshotJson)?.Shortages;
        if (scopeRows is not null && (approved!.ProposedReturnVisitAt is not { } agreedAt ||
            TestTimestamp(agreedAt) != TestTimestamp(plan.AppointmentAt)))
            throw new ConflictException("Giờ hẹn phải khớp báo cáo đã duyệt. Cần xác nhận lại lịch với KTV và khách hàng nếu giờ đã thay đổi.");
        if (scopeRows is not null)
        {
            var typeIds = scopeRows.Where(row => row.Missing > 0).Select(row => row.TypeId).Distinct().ToArray();
            if (typeIds.Length > 0)
            {
                await RentalStock.LockTypesAsync(db, typeIds, ct);
                if (await SupplementStockReasonAsync(jobId, scope.Request, scopeRows, ct) is { } reason)
                    throw new ConflictException(reason);
            }
        }
        var missing = await Faults.Where(x => x.ReplacementStockSerialId == null &&
                Trips.Any(t => t.Id == x.TripId && t.JobId == jobId)).ToArrayAsync(ct);
        if (scopeRows is null && missing.Any(x => x.SupplementReservedAt == null))
            throw new ConflictException("Kho chưa giữ đủ thiết bị bổ sung.");
        await Mf01Calendar.EnsureFreeAsync(db, job.TechnicianId, plan.EarliestDepartureAt, plan.ExpectedReturnAt,
            jobId, null, ct, now, true, plan.AppointmentAt);
        Trips.Add(new InstallationTrip { JobId = jobId, TechnicianId = job.TechnicianId, Number = last.Number + 1, PlanJson = Write(plan),
            SupplementSourceReportId = scopeRows is null ? null : approved!.Id });
        job.TripPlanJson = Write(plan);
        job.ScheduledAt = plan.AppointmentAt;
        job.ScheduledEndAt = plan.ExpectedCompletionAt;
        job.TripStartAt = plan.EarliestDepartureAt;
        job.TripEndAt = plan.ExpectedReturnAt;
        job.Status = (scopeRows?.All(x => x.Missing == 0) ?? missing.Length == 0)
            ? InstallationJobStatus.READY_TO_TRAVEL : InstallationJobStatus.ACCEPTED;
        job.Revision++;
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Đã lên lịch lắp đặt bổ sung",
            $"Xem lịch chuyến bổ sung của nhiệm vụ #{jobId}.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task RequireSupplementStockAsync(InstallationTrip trip, CancellationToken ct)
    {
        var report = await db.InstallationReports.Where(row => row.Id == trip.SupplementSourceReportId && row.Approved == true)
            .Select(row => row.FieldSnapshotJson).SingleOrDefaultAsync(ct);
        var scope = Snapshot(report)?.Shortages
            ?? throw new ConflictException("Chuyến bổ sung thiếu phạm vi thiết bị đã duyệt.");
        var issued = await ApprovedSerials(trip.JobId!.Value).Where(row => row.Report.TripId == trip.Id &&
                row.ProposalLineId != null && row.ReleasedAt == null && row.FieldUnavailableAt == null &&
                row.Device.Status == InventoryDeviceStatus.Issued)
            .GroupBy(row => new { Line = row.ProposalLineId!.Value, Type = row.Device.ProductId })
            .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Key, row => row.Count, ct);
        if (scope.Any(line => line.Missing > 0 && issued.GetValueOrDefault(new { Line = line.LineId, Type = line.TypeId }) != line.Missing))
            throw new ConflictException("Chuyến bổ sung chưa có đủ serial đã duyệt xuất kho.");
    }

    public async Task WarnOverrunsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WarnOvernightConflictsAsync(now, ct);
        var day = TechnicianCalendar.FieldDayStart(now);
        var active = await Trips.Include(x => x.Job).Where(x => x.DepartedAt != null && x.ReturnedAt == null &&
            x.DepartedAt >= day && x.JobId != null && x.Job!.TripEndAt < now && !x.OverrunNotified).ToArrayAsync(ct);
        foreach (var trip in active)
        {
            var technician = trip.TechnicianId;
            var due = trip.Job!.TripEndAt!.Value;
            var installationConflict = await db.InstallationJobs.AnyAsync(x => x.Id != trip.JobId && x.TechnicianId == technician &&
                x.Status != InstallationJobStatus.DECLINED && x.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
                x.Status != InstallationJobStatus.APPROVED && x.Status != InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE &&
                (x.TripStartAt ?? x.ScheduledAt) >= due && (x.TripStartAt ?? x.ScheduledAt) <= now, ct);
            var serviceConflict = await TechnicianCalendar.ReservedServices(db, now).AnyAsync(x => x.TechnicianId == technician && x.Status != ServiceJobStatus.CLOSED &&
                (x.DepartureAt ?? x.ScheduledAt) >= due && (x.DepartureAt ?? x.ScheduledAt) <= now, ct);
            if (!installationConflict && !serviceConflict) continue;
            var claimed = await Trips.Where(x => x.Id == trip.Id && x.ReturnedAt == null && !x.OverrunNotified)
                .ExecuteUpdateAsync(x => x.SetProperty(t => t.OverrunNotified, true), ct);
            if (claimed == 0) continue;
            var message = $"Nhiệm vụ #{trip.JobId} chưa về trụ sở và đã tới giờ công việc tiếp theo. Hãy kiểm tra và điều chỉnh lịch.";
            await WorkflowNotifications.AddForUserAsync(db, technician, "Công tác ảnh hưởng lịch làm việc", message, now, ct);
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Công tác ảnh hưởng lịch làm việc", message, now, ct);
        }
        var delays = await (from report in db.InstallationReports
                            join trip in Trips on report.FieldTripId equals (int?)trip.Id
                            where report.Approved == true && report.FieldComplete == false &&
                                report.ProposedReturnVisitAt <= now && trip.Job!.Status == InstallationJobStatus.WAITING_SUPPLEMENT &&
                                !trip.SupplementDelayNotified && Faults.Any(f => f.TripId == trip.Id && f.SupplementRequestedAt != null &&
                                    f.SupplementReservedAt == null && f.ReplacementStockSerialId == null)
                            select new { trip.Id, trip.TechnicianId, trip.JobId }).ToArrayAsync(ct);
        foreach (var trip in delays)
        {
            var claimed = await Trips.Where(x => x.Id == trip.Id && !x.SupplementDelayNotified)
                .ExecuteUpdateAsync(x => x.SetProperty(t => t.SupplementDelayNotified, true), ct);
            if (claimed == 0) continue;
            var message = $"Nhiệm vụ #{trip.JobId} chưa đủ thiết bị vào thời điểm dự kiến quay lại. Hãy điều chỉnh lịch với khách.";
            await WorkflowNotifications.AddForUserAsync(db, trip.TechnicianId, "Chưa đủ thiết bị bổ sung", message, now, ct);
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Chưa đủ thiết bị bổ sung", message, now, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task WarnOvernightConflictsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var day = TechnicianCalendar.FieldDayStart(now);
        var overnight = await Trips.AsNoTracking()
            .Where(t => t.DepartedAt < day && t.ReturnedAt == null)
            .Select(t => new { t.Id, t.JobId, t.RentalRetrievalId, t.TechnicianId })
            .ToArrayAsync(ct);
        if (overnight.Length == 0) return;

        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(74611002)", ct);
        var admins = await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct);
        foreach (var trip in overnight)
        {
            if (!await Trips.AnyAsync(t => t.Id == trip.Id && t.ReturnedAt == null, ct)) continue;
            var installations = await TechnicianCalendar.ReservedInstallations(db, trip.TechnicianId, now)
                .Where(j => j.Id != trip.JobId && j.ScheduledAt >= day &&
                    (j.InstallationRequest.CropConversionEstimateId != null ||
                     j.TripPlanJson == null && j.ScheduledAt < day.AddDays(1)) &&
                    !Trips.Any(t => t.JobId == j.Id && t.DepartedAt != null && t.ReturnedAt == null))
                .Select(j => new { j.Id, j.ScheduledAt }).ToArrayAsync(ct);
            // MF01 planned trips and surveys are notified by Mf01ScheduleRepository.
            var services = await TechnicianCalendar.ReservedServices(db, now)
                .Where(j => j.TechnicianId == trip.TechnicianId && (j.Status == ServiceJobStatus.ASSIGNED || j.Status == ServiceJobStatus.PENDING_ACCEPTANCE || j.Status == ServiceJobStatus.ACCEPTED) &&
                    j.ScheduledAt >= day)
                .Select(j => new { j.Id, j.ScheduledAt }).ToArrayAsync(ct);
            var affected = installations.Select(j => (j.ScheduledAt, Path: $"/app/installation-jobs/{j.Id}", Name: $"lắp đặt #{j.Id}"))
                .Concat(services.Select(j => (j.ScheduledAt, Path: $"/app/service-jobs?jobId={j.Id}", Name: $"dịch vụ #{j.Id}")))
                .OrderBy(j => j.ScheduledAt).ToArray();
            if (affected.Length == 0) continue;

            var technician = await db.Users.Where(u => u.Id == trip.TechnicianId).Select(u => u.FullName).SingleAsync(ct);
            var source = trip.JobId is int jobId ? $"lắp đặt #{jobId}" : $"thu hồi #{trip.RentalRetrievalId}";
            var subject = $"Công tác qua đêm · chuyến #{trip.Id}";
            foreach (var item in affected)
            {
                var at = item.ScheduledAt.ToOffset(TimeSpan.FromHours(7));
                var message = $"KTV {technician} chưa về HQ sau chuyến {source}. Lịch {item.Name} lúc {at:HH:mm dd/MM/yyyy} bị ảnh hưởng.";
                var notified = await db.Notifications.Where(n => n.Channel == NotificationChannel.WEB && n.Subject == subject &&
                        n.NavigationPath == item.Path && n.Message == message && admins.Contains(n.UserId))
                    .Select(n => n.UserId).ToArrayAsync(ct);
                foreach (var admin in admins.Except(notified))
                    await WorkflowNotifications.AddWebForUserAsync(db, admin, subject, message, now, ct, item.Path);
            }
        }
    }
}

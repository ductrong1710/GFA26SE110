using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRetrievalRepository
{
    public sealed record Replacement(int ExpectedRevision, int TechnicianId, string Note, int? ReplacementPreparationMinutes = null);

    public async Task<Mf01SchedulePlan?> ChangeTimeAsync(int id, int actor, Mf01ScheduleChange change,
        bool preview, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockWorkAsync(id, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {actor} FOR NO KEY UPDATE", ct);
        if (await AuthorizeAsync(actor, false, ct) || row.Trip.TechnicianId != actor)
            throw AccessDeniedException.OutsideScope();
        await Mf01Journal.CheckAsync(db, "retrieval", id, row.Revision, change, preview, ct);
        var plan = await RequireMutableAsync(row, ct);
        var previous = row.AppointmentAt;
        if (change.AppointmentAt is { } at)
        {
            plan = Mf01Calendar.Move(plan, at, clock.GetUtcNow(), change);
            await Mf01Calendar.EnsureFreeAsync(db, actor, plan.EarliestDepartureAt, plan.ExpectedReturnAt,
                null, null, ct, clock.GetUtcNow(), true, plan.AppointmentAt, id, replan: true);
            if (plan.EarliestDepartureAt <= clock.GetUtcNow()) throw new ConflictException("Giờ chuẩn bị đã qua.");
            if (preview) return Mf01Calendar.View(plan, row.Revision + 1);
            row.AppointmentAt = plan.AppointmentAt;
            row.TripStartAt = plan.EarliestDepartureAt;
            row.TripEndAt = plan.ExpectedReturnAt;
            row.Trip.PlanJson = Write(plan);
        }
        var now = clock.GetUtcNow();
        Record(row, actor, now, change.Outcome, new { previous, plan, change.Note, row.Trip.Number });
        await Mf01Journal.ContactAsync(db, "retrieval", id, row.Revision, row.Trip.Id, actor, previous, change, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return change.Agreed ? Mf01Calendar.View(plan, row.Revision) : null;
    }

    private async Task<InstallationTripPlan> RequireMutableAsync(RentalZoneRetrieval row, CancellationToken ct)
    {
        if (row.Status != RentalRetrievalStatus.Scheduled || row.Trip.DepartedAt != null || row.Trip.ReturnedAt != null ||
            await db.Missions.AnyAsync(m => m.RentalRetrievalId == row.Id &&
                (m.Status == MissionStatus.SCHEDULED || m.Status == MissionStatus.RUNNING), ct))
            throw new ConflictException("Chỉ đổi lịch trước khi đi và khi không có chuyến bay đang chờ hoặc thực hiện.");
        await RequireScopeAsync(row, clock.GetUtcNow(), ct);
        return Read<InstallationTripPlan>(row.Trip.PlanJson);
    }

    public async Task ReassignAsync(int id, int actor, Replacement input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AuthorizeAsync(actor, true, ct);
        var row = await LockWorkAsync(id, ct);
        var old = row.Trip.TechnicianId;
        RequireRevision(row, input.ExpectedRevision);
        if (old == input.TechnicianId || string.IsNullOrWhiteSpace(input.Note) || input.Note.Length > 1000)
            throw new FluentValidation.ValidationException("Chọn KTV khác và ghi lý do tối đa 1000 ký tự.");
        var plan = await RequireMutableAsync(row, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {input.TechnicianId} FOR NO KEY UPDATE", ct);
        var start = await new Mf01ScheduleRepository(db, clock).ReplacementStartAsync("retrieval", id,
            plan.LatestDepartureAt, plan.LatestDepartureAt.AddMinutes(-plan.PreparationMinutes),
            input.ReplacementPreparationMinutes, ct);
        plan = plan with { EarliestDepartureAt = start };
        await RequireTechnicianAsync(input.TechnicianId, plan, clock.GetUtcNow(), id, ct);
        var now = clock.GetUtcNow();
        if (plan.EarliestDepartureAt <= now) throw new ConflictException("Cần thống nhất lịch mới trước khi điều phối.");
        row.TripStartAt = start;
        row.Trip.PlanJson = Write(plan);
        row.Trip.TechnicianId = input.TechnicianId;
        Record(row, actor, now, "REASSIGNED", new { old, input.TechnicianId, input.Note, row.Trip.Number });
        db.Add(new Mf01ScheduleEvent
        {
            Kind = "retrieval", ResourceId = id, Revision = row.Revision, TripId = row.Trip.Id, ActorId = actor,
            Action = "REASSIGNED", At = now, PreviousEmployeeId = old, EmployeeId = input.TechnicianId,
            PreviousAt = row.AppointmentAt, AppointmentAt = row.AppointmentAt, Note = Mf01ScheduleRepository.ReplacementNote(input.Note.Trim(), input.ReplacementPreparationMinutes)
        });
        await WorkflowNotifications.AddWebForUserAsync(db, old, "Thay đổi phân công", $"Đã chuyển nhiệm vụ thu hồi #{id}.", now, ct);
        await WorkflowNotifications.AddWebForUserAsync(db, input.TechnicianId, "Phân công thu hồi",
            $"Bạn được giao nhiệm vụ thu hồi #{id}.", now, ct, $"/app/rental-retrievals/{id}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}

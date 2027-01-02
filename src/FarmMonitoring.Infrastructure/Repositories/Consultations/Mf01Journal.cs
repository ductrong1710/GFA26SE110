using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class Mf01Journal
{
    internal static IQueryable<Mf01ScheduleEvent> Events(AppDbContext db, string kind, int id) =>
        db.Set<Mf01ScheduleEvent>().Where(x => x.Kind == kind && x.ResourceId == id);

    internal static async Task CheckAsync(AppDbContext db, string kind, int id, int revision,
        Mf01ScheduleChange change, bool preview, CancellationToken ct)
    {
        change.Validate(preview);
        var last = await Events(db, kind, id).Where(e => e.Source == null).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        if (revision != change.ExpectedRevision || (last?.Id ?? 0) != change.ExpectedEventId)
            throw new ConflictException("Lịch hoặc phân công đã thay đổi. Hãy tải lại hồ sơ.");
        if (!change.Agreed && last?.Action == "DECLINED" && last.Revision == revision)
            throw new ConflictException("Đã ghi nhận khách không đồng ý thay đổi lịch.");
    }

    internal static async Task ContactAsync(AppDbContext db, string kind, int id, int revision, int? tripId,
        int actor, DateTimeOffset previous, Mf01ScheduleChange change, DateTimeOffset now, CancellationToken ct, bool awaitingStock = false)
    {
        var appointment = change.AppointmentAt?.ToUniversalTime() ?? previous;
        db.Add(new Mf01ScheduleEvent
        {
            Kind = kind, ResourceId = id, Revision = revision, TripId = tripId, ActorId = actor, EmployeeId = actor,
            Action = change.Outcome, At = now, PreviousAt = previous, AppointmentAt = appointment, Note = change.JournalNote()
        });
        var title = change.Agreed ? awaitingStock ? "Đã thống nhất lịch dự kiến, chờ kiểm tra kho và lịch" : "Nhân viên đã chốt lịch mới" : "Khách không đồng ý đổi lịch. Cần Admin điều phối";
        var target = kind switch { "survey" => "Khảo sát", "installation" => "Lắp đặt", _ => "Thu hồi" };
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, title,
            $"{target} #{id} · {appointment.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy} (giờ Việt Nam).", now, ct);
    }
}

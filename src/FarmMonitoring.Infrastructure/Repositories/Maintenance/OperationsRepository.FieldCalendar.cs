using System.Text.Json;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class OperationsRepository
{
    private sealed record CalendarTripSource(int Id, int Number, int TechnicianId, string PlanJson,
        DateTimeOffset? DepartedAt, DateTimeOffset? ReturnedAt);

    private sealed record CalendarTrip(string Key, string Type, int Id, int Number, int TechnicianId,
        string FarmName, string Status, DateTimeOffset ScheduledAt, DateTimeOffset TripStartAt,
        DateTimeOffset TripEndAt, DateTimeOffset? ReturnedAt, string Office);

    private async Task<CalendarTrip[]> FieldCalendarAsync(int? technicianId, DateTimeOffset periodStart,
        DateTimeOffset to, DateTimeOffset now, CancellationToken ct)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var trips = db.Set<InstallationTrip>().AsNoTracking();
        var jobRows = await (from t in trips
            join j in db.InstallationJobs.AsNoTracking() on t.JobId equals (int?)j.Id
            where (!technicianId.HasValue || t.TechnicianId == technicianId) &&
                (t.ReturnedAt == null || t.ReturnedAt >= periodStart) && (t.DepartedAt == null || t.DepartedAt < to) &&
                (t.DepartedAt != null || t.TechnicianId == j.TechnicianId &&
                    j.Status != InstallationJobStatus.DECLINED && j.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
                    (j.Status != InstallationJobStatus.PENDING_ACCEPTANCE || j.AcceptanceDeadlineAt > now))
            select new { Trip = new CalendarTripSource(t.Id, t.Number, t.TechnicianId, t.PlanJson, t.DepartedAt, t.ReturnedAt), Id = j.Id, Farm = j.InstallationRequest.Farm.Name, Status = j.Status }).ToArrayAsync(ct);
        var retrievalRows = await (from t in trips
            join r in db.Set<RentalZoneRetrieval>().AsNoTracking() on t.RentalRetrievalId equals (int?)r.Id
            join f in db.Farms.AsNoTracking() on r.FarmId equals f.Id
            where (!technicianId.HasValue || t.TechnicianId == technicianId) &&
                (t.ReturnedAt == null || t.ReturnedAt >= periodStart) && (t.DepartedAt == null || t.DepartedAt < to) &&
                (t.DepartedAt != null || r.ActiveTripId == t.Id && r.Status != RentalRetrievalStatus.Cancelled)
            select new { Trip = new CalendarTripSource(t.Id, t.Number, t.TechnicianId, t.PlanJson, t.DepartedAt, t.ReturnedAt), Id = r.Id, Farm = f.Name, Status = r.Status }).ToArrayAsync(ct);
        var result = new List<CalendarTrip>();
        void Add(CalendarTripSource t, string type, int id, string farm, string status)
        {
            var plan = JsonSerializer.Deserialize<InstallationTripPlan>(t.PlanJson, json);
            if (plan == null || plan.AppointmentAt == default) return;
            var start = t.DepartedAt is { } departed && departed < plan.EarliestDepartureAt ? departed : plan.EarliestDepartureAt;
            var end = t.ReturnedAt ?? (t.DepartedAt != null && now > plan.ExpectedReturnAt ? now : plan.ExpectedReturnAt);
            if (start >= to || end < periodStart) return;
            var state = t.ReturnedAt != null ? "COMPLETED" : t.DepartedAt != null
                ? now > plan.ExpectedReturnAt ? "OVERDUE_RETURN" : "IN_PROGRESS" : status;
            result.Add(new($"trip:{t.Id}", type, id, t.Number, t.TechnicianId, farm, state,
                plan.AppointmentAt, start, end, t.ReturnedAt, plan.OfficeName));
        }
        foreach (var row in jobRows)
            Add(row.Trip, "INSTALLATION", row.Id, row.Farm, row.Status.CurrentStatus().ToString());
        foreach (var row in retrievalRows)
            Add(row.Trip, "RETRIEVAL", row.Id, row.Farm, row.Status.ToString());

        // A first assignment has a plan before the KTV starts the first trip.
        var planned = await db.InstallationJobs.AsNoTracking().Where(j =>
            (!technicianId.HasValue || j.TechnicianId == technicianId) && j.TripPlanJson != null &&
            j.TripStartAt < to && j.TripEndAt >= periodStart &&
            j.Status != InstallationJobStatus.DECLINED && j.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
            (j.Status != InstallationJobStatus.PENDING_ACCEPTANCE || j.AcceptanceDeadlineAt > now) &&
            !trips.Any(t => t.JobId == j.Id))
            .Select(j => new { j.Id, j.TechnicianId, j.TripPlanJson, j.Status, Farm = j.InstallationRequest.Farm.Name }).ToArrayAsync(ct);
        foreach (var row in planned)
        {
            var plan = JsonSerializer.Deserialize<InstallationTripPlan>(row.TripPlanJson!, json);
            if (plan == null) continue;
            result.Add(new($"assignment:{row.Id}", "INSTALLATION", row.Id, 1, row.TechnicianId, row.Farm,
                row.Status.CurrentStatus().ToString(), plan.AppointmentAt, plan.EarliestDepartureAt, plan.ExpectedReturnAt, null, plan.OfficeName));
        }

        // The same provisional plans that reserve days in TechnicianCalendar must be visible to KTV.
        var pending = await (from r in db.InstallationReports.AsNoTracking()
            join j in db.InstallationJobs.AsNoTracking() on r.JobId equals j.Id
            where (!technicianId.HasValue || j.TechnicianId == technicianId) &&
                r.TechnicianId == j.TechnicianId && r.FieldComplete == false && r.Approved != false &&
                r.FieldSnapshotJson != null && (j.Status == InstallationJobStatus.REPORT_SUBMITTED || j.Status == InstallationJobStatus.WAITING_SUPPLEMENT) &&
                !db.InstallationReports.Any(later => later.JobId == r.JobId && later.Revision > r.Revision) &&
                !trips.Any(t => t.SupplementSourceReportId == r.Id)
            select new { r.Id, r.JobId, r.TechnicianId, r.FieldSnapshotJson, Farm = j.InstallationRequest.Farm.Name,
                Number = trips.Where(t => t.JobId == j.Id).Max(t => (int?)t.Number) ?? 0 }).ToArrayAsync(ct);
        foreach (var row in pending)
        {
            var snapshot = JsonSerializer.Deserialize<InstallationFieldRepository.ReportSnapshot>(row.FieldSnapshotJson!, json);
            if (snapshot?.ReturnPlan is not { } plan || snapshot.ReturnCondition == "needsScheduling" ||
                plan.EarliestDepartureAt <= now || plan.EarliestDepartureAt >= to || plan.ExpectedReturnAt < periodStart) continue;
            result.Add(new($"proposal:{row.Id}", "INSTALLATION", row.JobId, row.Number + 1, row.TechnicianId,
                row.Farm, snapshot.ReturnCondition ?? "pendingReview", plan.AppointmentAt,
                plan.EarliestDepartureAt, plan.ExpectedReturnAt, null, plan.OfficeName));
        }
        return result.OrderBy(x => x.TripStartAt).ToArray();
    }
}

using System.Data;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class Mf01ScheduleRepository(AppDbContext db, TimeProvider clock)
{
    private sealed record Access(bool Admin, bool Engineer, bool Technician);

    private async Task<Access> ScopeAsync(int actor, CancellationToken ct, bool embedded = false)
    {
        var roles = await db.UserRoles.Where(r => r.UserId == actor && r.User.IsActive).Select(r => r.Role.Name).ToArrayAsync(ct);
        var access = new Access(roles.Contains(RoleNames.FarmAdministrator), roles.Contains(RoleNames.FarmEngineer),
            roles.Contains(RoleNames.Technician));
        if (!embedded && !access.Admin && !access.Engineer && !access.Technician) throw AccessDeniedException.OutsideScope();
        return access;
    }

    private sealed class Row
    {
        public string Kind { get; set; } = "";
        public int Id { get; set; }
        public int? TripId { get; set; }
        public int Employee { get; set; }
        public int Revision { get; set; }
        public long EventId { get; set; }
        public DateTimeOffset Appointment { get; set; }
        public DateTimeOffset? Start { get; set; }
        public DateTimeOffset? Departure { get; set; }
        public DateTimeOffset? Return { get; set; }
        public DateTimeOffset? Deadline { get; set; }
        public DateTimeOffset? FullStart { get; set; }
        public bool MissionBusy { get; set; }
        public bool AdminAction { get; set; }
        public bool EmployeeAction { get; set; }
        public bool Eligible { get; set; }
        public bool Ready { get; set; }
        public bool Pending { get; set; }
        public bool Review { get; set; }
        public bool Waiting { get; set; }
        public bool Declined { get; set; }
        public bool Replace { get; set; }
        public bool Affected { get; set; }
        public bool Risk { get; set; }
        public bool Overdue { get; set; }
        public bool Changed { get; set; }
        public string? Source { get; set; }
        public string? Condition { get; set; }
        public int Priority { get; set; }
        public int? Responsible { get; set; }
    }

    // One row per current, unstarted resource. The saved trip JSON uses web naming.
    // Keep the query composable for PostgreSQL grouping, paging and the worker.
    private IQueryable<Row> Rows(DateTimeOffset now) => db.Database.SqlQuery<Row>($"""
        WITH plans(kind,id,trip,employee,revision,appointment,starts,departure,ends,eligible,ready,
                   pending,review,waiting,replacement,affected,deadline,full_start,mission_busy) AS (
          SELECT 'survey', c.id, null::integer, coalesce(c.engineer_id,0), p."Revision", p."ProposedAt", coalesce(p."WorkStartAt", gates.calculated),
                 p."ProposedAt" - p."DrivingDurationSeconds" * interval '1 second', p.expected_return_at,
                 gates.active AND p."ReviewStatus" IN ('APPROVED','RESCHEDULE_REQUESTED')
                   AND p."ReviewedBy" IS NOT NULL AND p."ReviewedAt" IS NOT NULL
                 AND NOT EXISTS (SELECT 1 FROM farm_surveys f WHERE f.consultation_id=c.id)
                 AND coalesce((SELECT h.action FROM consultation_history h WHERE h.consultation_id=c.id AND
                     h.action IN ('RETURN_REQUESTED','RETURN_APPROVED','RETURN_REJECTED',
                                  'CANCEL_REQUESTED','CANCEL_APPROVED','CANCEL_REJECTED')
                     ORDER BY h.id DESC LIMIT 1),'') NOT IN ('RETURN_REQUESTED','CANCEL_REQUESTED')
                 AND (p."AmountVnd"=0 OR EXISTS (
                     SELECT 1 FROM site_visit_payments r JOIN site_visit_proposals o ON o."Id"=r."ProposalId"
                     WHERE o."ConsultationId"=c.id AND r."ProposalId"=coalesce(p.inherited_payment_proposal_id,p."Id")
                       AND r."PaidAmountVnd"=p."AmountVnd" AND (r."Source"='MANUAL' AND r."VerifiedBy" IS NOT NULL OR r."Source"='PAYOS' AND EXISTS (
                         SELECT 1 FROM payos_transactions t WHERE t."Id"=r."PayOsTransactionId" AND t."ProposalId"=o."Id"
                         AND t."Status"='SUCCEEDED' AND t."VerifiedAt" IS NOT NULL AND t."AmountVnd"=r."PaidAmountVnd"
                         AND t."PaidAt"=r."PaidAt" AND t."PaymentType"='SITE_VISIT')))),
                 gates.active AND p."ReviewStatus"='APPROVED' AND p."ScheduledAt" IS NOT NULL
                 AND coalesce(p."WorkStartAt", gates.calculated) IS NOT NULL
                 AND (p."AmountVnd"=0 OR EXISTS (SELECT 1 FROM site_visit_payments receipt
                     JOIN site_visit_proposals original ON original."Id"=receipt."ProposalId"
                     WHERE original."ConsultationId"=c.id AND receipt."PaidAmountVnd"=p."AmountVnd"
                     AND receipt."ProposalId"=coalesce(p.inherited_payment_proposal_id,p."Id"))),
                 c.status='PENDING_ACCEPTANCE', p."ReviewStatus"='PENDING',
                 p."ReviewStatus"='RESCHEDULE_REQUESTED', c.status='NEEDS_REASSIGNMENT', p.affected_at IS NOT NULL,
                 null::timestamptz, p."ProposedAt" - (p."DrivingDurationSeconds" + p."PreparationDurationSeconds") * interval '1 second', false
          FROM site_visit_proposals p JOIN consultations c ON c.id=p."ConsultationId"
          CROSS JOIN LATERAL (
              SELECT c.status='IN_PROGRESS' AND coalesce((SELECT h.notes FROM consultation_history h
                    WHERE h.consultation_id=c.id AND h.action='PROCESSING_CHANNEL_SELECTED'
                    ORDER BY h.id DESC LIMIT 1),c.channel,c.preferred_channel,'')='ON_SITE'
                 AND NOT EXISTS (SELECT 1 FROM payos_transactions t JOIN site_visit_proposals o ON o."Id"=t."ProposalId"
                     WHERE o."ConsultationId"=c.id AND t."Status" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED')) active,
                 CASE WHEN p."DrivingDurationSeconds">0 AND p."PreparationDurationSeconds">0 THEN
                     p."ProposedAt" - (p."DrivingDurationSeconds"+p."PreparationDurationSeconds") * interval '1 second' END calculated
          ) gates
          WHERE p."Channel"='ON_SITE' AND p."ProposedAt" IS NOT NULL AND p.departed_at IS NULL
            AND p.survey_started_at IS NULL AND p.arrived_at IS NULL AND p.survey_completed_at IS NULL
            AND coalesce(p.work_status,'WAITING_DEPARTURE')='WAITING_DEPARTURE'
            AND p."ReviewStatus" IN ('APPROVED','RESCHEDULE_REQUESTED','PENDING')
            AND c.status IN ('IN_PROGRESS','PENDING_ACCEPTANCE','NEEDS_REASSIGNMENT')
            AND NOT EXISTS (SELECT 1 FROM site_visit_proposals n WHERE n."ConsultationId"=c.id AND n."Revision">p."Revision")
          UNION ALL
          SELECT 'installation', j.id, t."Id", j.technician_id, j.revision, j.scheduled_at, j.trip_start_at,
                 (j.trip_plan_json->>'latestDepartureAt')::timestamptz, j.trip_end_at,
                 j.status IN ('ACCEPTED','STOCK_REVIEW','READY_TO_TRAVEL','AWAITING_DEVICE_RECEIPT')
                 AND NOT EXISTS (SELECT 1 FROM installation_stock_reports b
                     WHERE b."JobId"=j.id AND b."Status"='PickupBlocked'),
                 j.status IN ('READY_TO_TRAVEL','AWAITING_DEVICE_RECEIPT') AND
                    (t."SupplementSourceReportId" IS NULL OR j.trip_start_at <= {now}),
                 j.status='PENDING_ACCEPTANCE' AND j.acceptance_deadline_at > {now}, false, false,
                 j.status IN ('DECLINED','ACCEPTANCE_EXPIRED') OR
                    (j.status='PENDING_ACCEPTANCE' AND j.acceptance_deadline_at <= {now}), false,
                 CASE WHEN j.status='PENDING_ACCEPTANCE' THEN j.acceptance_deadline_at END,
                 (j.trip_plan_json->>'latestDepartureAt')::timestamptz -
                 (j.trip_plan_json->>'preparationMinutes')::integer * interval '1 minute', false
          FROM installation_jobs j JOIN installation_requests r ON r.id=j.installation_request_id
          LEFT JOIN installation_trips t ON t."JobId"=j.id AND t."ReturnedAt" IS NULL
          WHERE r.crop_conversion_estimate_id IS NULL AND r.status='APPROVED' AND j.trip_plan_json IS NOT NULL
            AND t."DepartedAt" IS NULL AND j.status IN ('ACCEPTED','STOCK_REVIEW','READY_TO_TRAVEL',
                'AWAITING_DEVICE_RECEIPT','PENDING_ACCEPTANCE','DECLINED','ACCEPTANCE_EXPIRED')
          UNION ALL
          SELECT 'retrieval', r."Id", t."Id", t."TechnicianId", r."Revision", r."AppointmentAt", r."TripStartAt",
                 (t."PlanJson"->>'latestDepartureAt')::timestamptz, r."TripEndAt", true,
                 r."TripStartAt"<={now}, false, false, false, false, false, null,
                 (t."PlanJson"->>'latestDepartureAt')::timestamptz -
                 (t."PlanJson"->>'preparationMinutes')::integer * interval '1 minute',
                 EXISTS (SELECT 1 FROM missions m WHERE m.rental_retrieval_id=r."Id" AND m.status IN ('SCHEDULED','RUNNING'))
          FROM rental_zone_retrievals r JOIN installation_trips t ON t."Id"=r."ActiveTripId"
          WHERE r."Status"='Scheduled' AND t."DepartedAt" IS NULL AND t."ReturnedAt" IS NULL
        ), journeys AS (
          SELECT "TechnicianId" employee, 'trip:' || "Id" source, "DepartedAt" departed, "ReturnedAt" returned
          FROM installation_trips WHERE "DepartedAt" IS NOT NULL
          UNION ALL
          SELECT coalesce(p.work_engineer_id,c.engineer_id), 'survey:' || p."Id", p.departed_at,
                 coalesce(p.returned_at, CASE WHEN p.work_status='COMPLETED' THEN p.survey_completed_at END)
          FROM site_visit_proposals p JOIN consultations c ON c.id=p."ConsultationId" WHERE p.departed_at IS NOT NULL
          UNION ALL
          SELECT technician_id, 'service:' || job_id || ':' || number, departure_at, returned_at
          FROM service_visits WHERE departure_at IS NOT NULL
        ), flags AS MATERIALIZED (
          SELECT p.kind "Kind", p.id "Id", p.employee "Employee", p.trip "TripId", p.revision "Revision",
                 p.deadline "Deadline", p.full_start "FullStart", p.mission_busy "MissionBusy",
                 p.appointment "Appointment", p.starts "Start", p.departure "Departure", p.ends "Return",
                 coalesce((SELECT max(h."Id") FROM mf01_schedule_events h WHERE h."Kind"=p.kind AND h."ResourceId"=p.id
                    AND h."Source" IS NULL),0) "EventId", coalesce(custody."ResponsibleId",
                    CASE WHEN issued.found THEN p.employee END) "Responsible",
                 p.eligible "Eligible", p.ready AND (p.kind<>'installation' OR issued.found) "Ready", p.pending "Pending", p.review "Review",
                 p.waiting OR coalesce(e."Action"='REQUESTED',false) "Waiting",
                 coalesce(e."Action"='DECLINED',false) "Declined", p.replacement "Replace",
                 p.affected OR coalesce(q.hit,false) OR (p.kind='installation' AND (p.pending OR p.replacement)
                     AND EXISTS (SELECT 1 FROM installation_trips earlier
                       WHERE earlier."TechnicianId"=coalesce(custody."ResponsibleId",e."PreviousEmployeeId")
                         AND earlier."DepartedAt" <= {now} AND earlier."DepartedAt" < p.starts
                         AND coalesce(earlier."ReturnedAt",{now}) >=
                             (date_trunc('day',p.starts AT TIME ZONE 'Asia/Ho_Chi_Minh') AT TIME ZONE 'Asia/Ho_Chi_Minh'))) "Affected", q.source "Source",
                 (p.eligible OR p.ready) AND {now} >= p.appointment "Overdue",
                 coalesce((p.eligible OR p.ready) AND {now} > p.departure AND {now} < p.appointment,false) "Risk",
                 EXISTS (SELECT 1 FROM mf01_schedule_events h WHERE h."Kind"=p.kind AND h."ResourceId"=p.id
                     AND h."TripId" IS NOT DISTINCT FROM p.trip AND h."AppointmentAt"=p.appointment
                     AND (h."Action"='AGREED' OR h."PreviousAt"<>h."AppointmentAt")) "Changed"
          FROM plans p
          LEFT JOIN LATERAL (SELECT * FROM mf01_schedule_events h WHERE h."Kind"=p.kind AND h."ResourceId"=p.id
             AND h."Source" IS NULL AND h."AppointmentAt"=p.appointment AND h."TripId" IS NOT DISTINCT FROM p.trip
             ORDER BY h."Id" DESC LIMIT 1) e ON true
          CROSS JOIN LATERAL (SELECT EXISTS (
             SELECT 1 FROM installation_stock_reports r JOIN installation_stock_serials s ON s."ReportId"=r."Id"
             JOIN inventory_devices d ON d."Id"=s."InventoryDeviceId"
             WHERE p.kind='installation' AND r."JobId"=p.id AND r."Status"='Approved'
               AND s."ReleasedAt" IS NULL AND d."Status"='Issued') found) issued
          LEFT JOIN LATERAL (SELECT "ResponsibleId" FROM mf01_schedule_events h WHERE h."Kind"=p.kind AND h."ResourceId"=p.id
             AND h."TripId" IS NOT DISTINCT FROM p.trip AND h."ResponsibleId" IS NOT NULL ORDER BY h."Id" DESC LIMIT 1) custody ON true
          LEFT JOIN LATERAL (
             SELECT source, (coalesce(returned,{now}) >=
                 (date_trunc('day', coalesce(p.starts,p.appointment) AT TIME ZONE 'Asia/Ho_Chi_Minh') AT TIME ZONE 'Asia/Ho_Chi_Minh')) hit
             FROM journeys j WHERE j.employee=p.employee AND j.departed <= {now} AND
               j.departed < (date_trunc('day', coalesce(p.ends,p.appointment) AT TIME ZONE 'Asia/Ho_Chi_Minh') + interval '1 day') AT TIME ZONE 'Asia/Ho_Chi_Minh' AND
               (j.returned IS NULL OR j.returned >=
                 (date_trunc('day', coalesce(p.starts,p.appointment) AT TIME ZONE 'Asia/Ho_Chi_Minh') AT TIME ZONE 'Asia/Ho_Chi_Minh'))
             ORDER BY hit DESC, j.departed DESC LIMIT 1
          ) q ON true
        ), ranked AS (
          SELECT *, ("Affected" OR "Review" OR "Declined" OR "Replace") "AdminAction",
                 ("Pending" OR (("Eligible" OR "Ready") AND NOT "Declined" AND NOT "MissionBusy" AND
                  ("Affected" OR "Overdue" OR "Risk" OR "Waiting"))) "EmployeeAction",
                 CASE WHEN "Affected" THEN 1 WHEN "Overdue" THEN 2 WHEN "Declined" OR "Replace" OR "Waiting" THEN 3
                      WHEN "Review" THEN 4 WHEN "Risk" THEN 5 WHEN "Changed" THEN 6 ELSE 7 END "Priority"
          FROM flags
        )
        SELECT *, (ARRAY['AFFECTED','OVERDUE','WAITING_RESCHEDULE','PENDING_REVIEW','AT_RISK','RESCHEDULED'])["Priority"] "Condition"
        FROM ranked
        """);

    internal Task<bool> AffectedAsync(string kind, int id, CancellationToken ct) =>
        Rows(clock.GetUtcNow()).AnyAsync(x => x.Kind == kind && x.Id == id && x.Affected, ct);

    internal async Task<DateTimeOffset> ReplacementStartAsync(string kind, int id, DateTimeOffset departure,
        DateTimeOffset fullStart, int? minutes, CancellationToken ct)
    {
        var start = fullStart;
        if (minutes is int duration)
        {
            if (duration < 0 || duration > (departure - fullStart).TotalMinutes ||
                !await AffectedAsync(kind, id, ct))
                throw new ConflictException("Chỉ nhập kế hoạch chuẩn bị riêng trong định mức khi lịch bị ảnh hưởng.");
            start = departure.AddMinutes(-duration);
        }
        if (start <= clock.GetUtcNow())
            throw new ConflictException("Người thay thế không còn đủ thời gian chuẩn bị và di chuyển.");
        return start;
    }

    internal static string? ReplacementNote(string? note, int? minutes)
    {
        if (minutes == null) return note;
        if (string.IsNullOrWhiteSpace(note)) throw new ValidationException("Ghi căn cứ cho kế hoạch người thay thế.");
        var result = $"Kế hoạch người thay thế cần {minutes} phút chuẩn bị. {note.Trim()}";
        if (result.Length > 1000) throw new ValidationException("Ghi chú kế hoạch vượt quá 1000 ký tự.");
        return result;
    }

    private static readonly string[] Conditions =
        ["AFFECTED", "OVERDUE", "WAITING_RESCHEDULE", "PENDING_REVIEW", "AT_RISK", "RESCHEDULED"];

    private IQueryable<Row> Visible(int actor, Access access, DateTimeOffset now)
    {
        var query = Rows(now);
        return access.Admin ? query : query.Where(x => x.Employee == actor &&
            (x.Kind == "survey" ? access.Engineer : access.Technician));
    }

    public async Task<Dictionary<int, Mf01ScheduleView>> ForResourcesAsync(int actor, string kind, int[] ids,
        CancellationToken ct, bool embedded = true)
    {
        if (ids.Length == 0) return [];
        var access = await ScopeAsync(actor, ct, embedded);
        var now = clock.GetUtcNow();
        var rows = await Visible(actor, access, now).Where(x => x.Kind == kind && ids.Contains(x.Id)).ToArrayAsync(ct);
        return rows.ToDictionary(x => x.Id, x => View(x, access, now));
    }

    public async Task<object> ListAsync(int actor, string? condition, bool? needsAction, int page, int pageSize,
        string? kind, int? id, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100 || page > int.MaxValue / pageSize ||
            condition != null && !Conditions.Contains(condition) || kind != null && kind is not ("survey" or "installation" or "retrieval"))
            throw new ValidationException("Bộ lọc hoặc phân trang không hợp lệ.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var access = await ScopeAsync(actor, ct);
        var now = clock.GetUtcNow();
        var query = Visible(actor, access, now);
        if (kind != null) query = query.Where(x => x.Kind == kind);
        if (id.HasValue) query = query.Where(x => x.Id == id);
        var counts = await query.GroupBy(x => new { x.Priority, Action = access.Admin ? x.AdminAction : x.EmployeeAction })
            .Select(g => new { g.Key.Priority, g.Key.Action, Total = g.Count() }).ToArrayAsync(ct);
        if (condition != null) query = query.Where(x => x.Condition == condition);
        if (needsAction.HasValue) query = query.Where(x => (access.Admin ? x.AdminAction : x.EmployeeAction) == needsAction.Value);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.Priority).ThenBy(x => x.Appointment).ThenBy(x => x.Kind).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return new
        {
            serverNow = now, page, pageSize, total, needsActionCount = counts.Where(c => c.Action).Sum(c => c.Total),
            counts = Conditions.ToDictionary(c => c, c => counts.Where(x => x.Priority == Array.IndexOf(Conditions, c) + 1).Sum(x => x.Total)),
            items = rows.Select(x => View(x, access, now)).ToArray()
        };
    }

    private static Mf01ScheduleView View(Row row, Access access, DateTimeOffset now)
    {
        var warnings = new List<string>();
        var blocked = new List<string>();
        var actions = new List<string>();
        if (row.Affected) warnings.Add("AFFECTED");
        if (row.Overdue) warnings.Add("OVERDUE");
        if (row.Risk) warnings.Add("AT_RISK");
        if (row.Source != null && !row.Affected) warnings.Add("PREVIOUS_TRIP_OPEN");
        if (row.Waiting) warnings.Add("WAITING_RESCHEDULE");
        if (row.Review) warnings.Add("PENDING_REVIEW");
        if (row.Declined) warnings.Add("CUSTOMER_DECLINED");
        if (row.Replace || row.Declined) warnings.Add("ADMIN_REASSIGN");
        if (row.Pending) warnings.Add("AWAITING_ACCEPTANCE");
        if (row.Affected || row.Source != null) blocked.Add("FIELD_DAY_CONFLICT");
        if (row.Overdue) blocked.Add("APPOINTMENT_EXPIRED");
        if (!row.Ready || !row.Eligible && row.Kind != "survey") blocked.Add(row.Kind switch
        {
            "survey" => "CHECK_APPROVAL_PAYMENT_AND_ASSIGNMENT",
            "installation" => "CHECK_ASSIGNMENT_STOCK_AND_TRIP_WINDOW",
            _ => "CHECK_RETRIEVAL_WINDOW"
        });
        // A scheduled survey may depart on its original receipt. Reusing it for
        // another appointment still requires confirmed payment provenance.
        var canDepart = !access.Admin && blocked.Count == 0;
        if (row.Kind == "survey" && !row.Eligible && row.Ready) blocked.Add("CHECK_RESCHEDULE_ELIGIBILITY");
        if (row.MissionBusy) blocked.Add("MISSION_BLOCKS_SCHEDULE_CHANGE");
        var canReschedule = !access.Admin && row.Eligible && !row.MissionBusy;
        var handoff = row.Kind == "survey" && SiteVisitLeadTimePolicy.NeedsNewAppointment(row.Affected, row.Departure, now);
        var canReassign = access.Admin && (row.Eligible || row.Replace || row.Pending) && !row.Review && !row.MissionBusy &&
            (handoff || (row.Affected ? row.Departure : row.FullStart ?? row.Start) > now);
        if (canReassign && handoff) warnings.Add("REASSIGN_TO_RESCHEDULE");
        if (access.Admin && !canReassign && (row.FullStart ?? row.Start) <= now) blocked.Add("NEW_TIME_REQUIRED_FOR_REASSIGNMENT");
        if (canDepart) actions.Add("DEPART");
        if (canReschedule) actions.Add("RESCHEDULE");
        if (access.Admin && row.Eligible && !row.MissionBusy && !row.Waiting && !row.Declined) actions.Add("REQUEST_RESCHEDULE");
        if (canReassign) actions.Add("REASSIGN");
        if (access.Admin && row.Review) actions.Add("REVIEW");
        if (!access.Admin && row.Pending) actions.Add("RESPOND");
        var refresh = TechnicianCalendar.FieldDayStart(now).AddDays(1);
        void At(DateTimeOffset? time)
        {
            if (time is { } value && value > now && value < refresh) refresh = value;
        }
        At(row.Start);
        At(row.FullStart);
        At(row.Deadline);
        At(row.Departure);
        At(row.Departure?.AddMicroseconds(1));
        At(row.Appointment);
        long Elapsed(DateTimeOffset start)
        {
            var minutes = (now - start).Ticks / TimeSpan.TicksPerMinute;
            At(start.AddMinutes(minutes + 1));
            return minutes;
        }
        long? late = row.Risk && row.Departure is { } departure ? Elapsed(departure) : null;
        long? overdue = row.Overdue ? Elapsed(row.Appointment) : null;
        var next = row.Review || row.Declined || row.Replace || row.Affected && access.Admin && canReassign
            ? "ADMIN" : row.Kind == "survey" ? "AE" : "TECHNICIAN";
        return new(row.Kind, row.Id, row.TripId, row.Employee,
            access.Admin || row.Responsible == row.Employee ? row.Responsible : null, row.Pending ? row.Employee : null,
            row.Revision, row.EventId, row.Appointment, row.Start, row.Departure, row.Return, row.Condition,
            warnings, access.Admin ? row.AdminAction : row.EmployeeAction, row.Priority, next,
            actions, blocked, access.Admin || !row.Pending && !row.Replace ? row.Source : null, canDepart, canReschedule, canReassign, now, refresh, late, overdue,
            canReassign && !handoff && row.FullStart <= now, row.Deadline);
    }

    public async Task<object> HistoryAsync(int actor, string kind, int id, long? before, CancellationToken ct)
    {
        var access = await ScopeAsync(actor, ct);
        if (!access.Admin)
        {
            var allowed = kind switch
            {
                "survey" => access.Engineer && await db.Set<Consultation>().AnyAsync(c => c.Id == id && c.EngineerId == actor, ct),
                "installation" => access.Technician && await db.InstallationJobs.AnyAsync(j => j.Id == id && j.TechnicianId == actor, ct),
                "retrieval" => access.Technician && await db.Set<RentalZoneRetrieval>().AnyAsync(r => r.Id == id && r.Trip.TechnicianId == actor, ct),
                _ => false
            };
            if (!allowed) throw AccessDeniedException.OutsideScope();
        }
        var events = await Mf01Journal.Events(db, kind, id).AsNoTracking()
            .Where(e => (before == null || e.Id < before) && (access.Admin || e.EmployeeId == actor))
            .OrderByDescending(e => e.Id).Take(50).ToArrayAsync(ct);
        if (!access.Admin)
            foreach (var entry in events)
            {
                entry.PreviousEmployeeId = null;
                if (entry.ResponsibleId != actor) entry.ResponsibleId = null;
                if (entry.ActorId != actor) { entry.ActorId = null; entry.Note = null; }
            }
        return events;
    }

    public sealed record ContactRequest(int ExpectedRevision, long ExpectedEventId, string Note);

    public async Task RequestAsync(int actor, string kind, int id, ContactRequest input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!(await ScopeAsync(actor, ct)).Admin) throw AccessDeniedException.OutsideScope();
        if (string.IsNullOrWhiteSpace(input.Note) || input.Note.Length > 1000)
            throw new ValidationException("Nhập lý do yêu cầu hẹn lại, tối đa 1000 ký tự.");
        switch (kind)
        {
            case "survey":
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM consultations WHERE id={id} FOR UPDATE", ct);
                break;
            case "installation":
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM installation_jobs WHERE id={id} FOR UPDATE", ct);
                break;
            case "retrieval":
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id=(SELECT \"RentalId\" FROM rental_zone_retrievals WHERE \"Id\"={id}) FOR UPDATE", ct);
                break;
            default: throw new ValidationException("Loại lịch không hợp lệ.");
        }
        var now = clock.GetUtcNow();
        var row = await Rows(now).SingleOrDefaultAsync(x => x.Kind == kind && x.Id == id, ct);
        if (row == null || !row.Eligible || row.MissionBusy || row.Waiting || row.Declined || row.EventId != input.ExpectedEventId ||
            row.Revision != input.ExpectedRevision)
            throw new ConflictException("Lịch đã thay đổi hoặc không còn phù hợp để yêu cầu liên hệ.");
        db.Add(new Mf01ScheduleEvent { Kind = kind, ResourceId = id, TripId = row.TripId, Revision = row.Revision,
            ActorId = actor, EmployeeId = row.Employee, At = now, PreviousAt = row.Appointment,
            AppointmentAt = row.Appointment, Note = input.Note.Trim(), Action = "REQUESTED" });
        await WorkflowNotifications.AddWebForUserAsync(db, row.Employee, "Admin yêu cầu hẹn lại",
            $"{kind} #{id} · {input.Note.Trim()}", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // Each batch re-reads live plans. A database lock serializes worker replicas.
    public async Task NotifyAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtext('mf01-schedule-notify')) AS \"Value\"")
            .SingleAsync(ct)) return;
        var now = clock.GetUtcNow();
        var rows = await Rows(now).Where(x => (x.Risk || x.Overdue || x.Affected) && !x.Pending && !x.Replace &&
            !db.Set<Mf01ScheduleEvent>().Any(e => e.Kind == x.Kind && e.ResourceId == x.Id &&
                e.EmployeeId == x.Employee && e.AppointmentAt == x.Appointment &&
                e.Action == (x.Affected ? "AFFECTED" : x.Overdue ? "OVERDUE" : "AT_RISK") &&
                (!x.Affected || x.Source == null || e.Source == x.Source || x.Kind == "survey")))
            .OrderBy(x => x.Appointment).ThenBy(x => x.Kind).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct);
        if (rows.Length > 0)
        {
            var admins = await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct);
            var employees = rows.Select(x => x.Employee).Distinct().ToArray();
            var active = await db.Users.Where(x => employees.Contains(x.Id) && x.IsActive).Select(x => x.Id).ToArrayAsync(ct);
            foreach (var row in rows)
            {
                var action = row.Affected ? "AFFECTED" : row.Overdue ? "OVERDUE" : "AT_RISK";
                var title = row.Affected ? "Lịch công tác bị ảnh hưởng" : row.Overdue ? "Đã quá giờ hẹn" : "Trễ giờ xuất phát";
                db.Add(new Mf01ScheduleEvent
                {
                    Kind = row.Kind, ResourceId = row.Id, EmployeeId = row.Employee, TripId = row.TripId,
                    Revision = row.Revision, PreviousAt = row.Appointment, AppointmentAt = row.Appointment,
                    At = now, Action = action, Source = row.Affected && row.Source != null ? row.Source : $"clock:{row.Employee}:{row.Appointment.UtcTicks}"
                });
                var message = $"{row.Kind} #{row.Id} · {row.Appointment.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam).";
                foreach (var user in active.Where(i => i == row.Employee).Concat(row.Affected ? admins : []).Distinct())
                    db.Notifications.Add(new() { UserId = user, Channel = NotificationChannel.WEB, Subject = title,
                        Message = message, Status = NotificationStatus.UNREAD, CreatedAt = now });
            }
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
}

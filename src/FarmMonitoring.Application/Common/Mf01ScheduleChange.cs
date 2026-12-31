using System.Text.Json.Serialization;
using FluentValidation;

namespace FarmMonitoring.Application.Common;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Mf01ScheduleChange(int ExpectedRevision, long ExpectedEventId, string Outcome,
    DateTimeOffset? AppointmentAt = null, string? Note = null, int? RemainingPreparationMinutes = null)
{
    public bool Agreed => Outcome == "AGREED";

    public string? JournalNote() => RemainingPreparationMinutes is int remaining
        ? $"Nhân viên xác nhận còn {remaining} phút chuẩn bị. {Note?.Trim()}".TrimEnd() : Note?.Trim();

    public DateTimeOffset WorkStart(DateTimeOffset previous, DateTimeOffset fullStart, DateTimeOffset departure,
        DateTimeOffset now)
    {
        if (RemainingPreparationMinutes is not int remaining) return fullStart;
        var offset = TimeSpan.FromHours(7);
        var today = now.ToOffset(offset).Date;
        if (!Agreed || AppointmentAt is not { } at || at.ToOffset(offset).Date != today ||
            previous.ToOffset(offset).Date != today || remaining < 0 || remaining > (departure - fullStart).TotalMinutes)
            throw new ConflictException("Chỉ xác nhận thời gian chuẩn bị còn lại trong cùng ngày và trong định mức gốc.");
        return departure.AddMinutes(-remaining);
    }

    public void Validate(bool preview)
    {
        if (ExpectedRevision < 0 || ExpectedEventId < 0 || Outcome is not ("AGREED" or "DECLINED") ||
            Agreed != AppointmentAt.HasValue || preview && !Agreed ||
            RemainingPreparationMinutes < 0 || !Agreed && RemainingPreparationMinutes.HasValue ||
            JournalNote()?.Length > 1000 || Note?.Length > 1000 || !Agreed && string.IsNullOrWhiteSpace(Note))
            throw new ValidationException("Chọn đồng ý và giờ hẹn mới hoặc không đồng ý và ghi rõ lý do.");
    }
}

public sealed record Mf01SchedulePlan(int Revision, DateTimeOffset WorkStartAt, DateTimeOffset ExpectedDepartureAt,
    DateTimeOffset AppointmentAt, DateTimeOffset ExpectedCompletionAt, DateTimeOffset ExpectedReturnAt);

public sealed record Mf01ScheduleView(
    string Kind, int Id, int? TripId, int EmployeeId, int? ResponsibleId, int? PendingEmployeeId,
    int ScheduleRevision, long EventId, DateTimeOffset ScheduledAt, DateTimeOffset? WorkStartAt,
    DateTimeOffset? ExpectedDepartureAt, DateTimeOffset? ExpectedReturnAt, string? ScheduleCondition,
    IReadOnlyList<string> ScheduleWarnings, bool RequiresScheduleAction, int SchedulePriority,
    string NextActor, IReadOnlyList<string> AllowedActions, IReadOnlyList<string> BlockedReasons,
    string? Source, bool CanDepart, bool CanReschedule, bool CanReassign,
    DateTimeOffset ServerNow, DateTimeOffset NextRefreshAt, long? LateMinutes, long? OverdueMinutes,
    bool RequiresReplacementPlan, DateTimeOffset? AcceptanceDeadlineAt);

using System.Text.Json.Serialization;
using FluentValidation;

namespace FarmMonitoring.Application.Common;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Mf01ScheduleChange(int ExpectedRevision, long ExpectedEventId, string Outcome,
    DateTimeOffset? AppointmentAt = null, string? Note = null)
{
    public bool Agreed => Outcome == "AGREED";

    public void Validate(bool preview)
    {
        if (ExpectedRevision < 0 || ExpectedEventId < 0 || Outcome is not ("AGREED" or "DECLINED") ||
            Agreed != AppointmentAt.HasValue || preview && !Agreed ||
            Note?.Length > 1000 || !Agreed && string.IsNullOrWhiteSpace(Note))
            throw new ValidationException("Chọn đồng ý và giờ hẹn mới hoặc không đồng ý và ghi rõ lý do.");
    }
}

public sealed record Mf01SchedulePlan(int Revision, DateTimeOffset WorkStartAt, DateTimeOffset ExpectedDepartureAt,
    DateTimeOffset AppointmentAt, DateTimeOffset ExpectedCompletionAt, DateTimeOffset ExpectedReturnAt);

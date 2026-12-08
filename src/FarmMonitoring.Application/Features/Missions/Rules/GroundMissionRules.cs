using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Missions;

public static class GroundMissionRules
{
    public static void RequireRevision(Mission mission, int? revision)
    {
        if (mission.ExecutionMode != MissionExecutionMode.GROUND_COLLECTION)
            throw new ConflictException("Nhiệm vụ không thuộc chế độ thu thập mặt đất.");
        if (revision is null || revision < 0 || revision != mission.PlanRevision)
            throw new ConflictException("PLAN_CHANGED_DOWNLOAD_AGAIN");
    }

    public static void ValidateStart(Mission mission, int? revision, DateTimeOffset now)
    {
        RequireRevision(mission, revision);
        if (mission.DownloadedPlanRevision != mission.PlanRevision)
            throw new ConflictException("Bộ thu chưa xác nhận tải đúng phiên bản nhiệm vụ mặt đất.");
        if (mission.Status is not (MissionStatus.SCHEDULED or MissionStatus.RUNNING))
            throw new ConflictException("Nhiệm vụ mặt đất không còn ở trạng thái có thể bắt đầu.");
        if (mission.ScheduledStartAt is null || mission.ScheduledEndAt is null ||
            now < mission.ScheduledStartAt || now >= mission.ScheduledEndAt)
            throw new ConflictException("Ngoài thời gian thu thập mặt đất đã lên lịch.");
    }

    public static bool CanAcceptCollection(Mission mission, DateTimeOffset collectedAt) =>
        mission.StartedAt is { } started && mission.ScheduledEndAt is { } end &&
        collectedAt >= started && collectedAt < end &&
        (mission.CompletedAt is null || collectedAt <= mission.CompletedAt);
}

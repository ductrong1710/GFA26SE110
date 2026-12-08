using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Missions;

/// <summary>Planning compatibility with the ESP32 mission_flight profile; never executes flight commands.</summary>
public static class TelloMissionRules
{
    public static bool Applies(Mission mission) =>
        mission.ExecutionMode == MissionExecutionMode.UAV_FLIGHT && mission.Uav?.Model?.Contains("Tello", StringComparison.OrdinalIgnoreCase) == true;

    public static void ValidateAndNormalize(Mission mission)
    {
        if (!Applies(mission)) return;
        if (mission.Waypoints.Count is < 1 or > 16 || mission.Targets.Count is < 1 or > 8)
            throw new BusinessRuleException("Nhiệm vụ Tello cần 1–16 điểm hành trình và 1–8 mục tiêu.");

        var steps = 0;
        decimal x = 0, y = 0;
        foreach (var waypoint in mission.Waypoints.OrderBy(w => w.SequenceNo))
        {
            if (waypoint.LocalX is not decimal nextX || waypoint.LocalY is not decimal nextY)
                throw new BusinessRuleException("Điểm hành trình Tello cần tọa độ cục bộ localX và localY tính bằng mét. Không thể dùng GPS để xác định lộ trình Tello.");
            if (Math.Abs(nextX) > 100 || Math.Abs(nextY) > 100 || !Centimeters(nextX) || !Centimeters(nextY))
                throw new BusinessRuleException("Tọa độ cục bộ Tello phải nằm trong khoảng ±100 mét với độ chính xác đến xentimét.");
            if (waypoint.AltitudeM is not decimal altitude || altitude is < 0.8m or > 1.2m || !Centimeters(altitude))
                throw new BusinessRuleException("Độ cao điểm hành trình Tello phải từ 0,8 đến 1,2 mét, chính xác đến xentimét (độ cao danh định 1 mét).");
            var action = waypoint.ActionType?.Trim().ToUpperInvariant();
            action = action switch { null or "" => "MOVE", "COLLECT_SENSOR" => "COLLECT", "WAIT" => "HOLD", _ => action };
            if (action is not ("MOVE" or "HOLD" or "COLLECT"))
                throw new BusinessRuleException("Thao tác tại điểm hành trình Tello phải là MOVE, HOLD hoặc COLLECT.");
            if (waypoint.PlannedHoldSeconds is < 0 or > 30)
                throw new BusinessRuleException("Thời gian dừng tại điểm hành trình Tello phải từ 0 đến 30 giây.");
            var hasTargets = mission.Targets.Any(t => ReferenceEquals(t.Waypoint, waypoint) ||
                waypoint.Id > 0 && t.WaypointId == waypoint.Id);
            if ((action == "COLLECT") != hasTargets)
                throw new BusinessRuleException("Mỗi điểm COLLECT cần có mục tiêu và mọi mục tiêu phải được gán cho một điểm COLLECT.");
            waypoint.ActionType = action;
            waypoint.PlannedHoldSeconds ??= 0;
            // Firmware emits an altitude step and waypoint marker even when no movement is needed.
            steps += 2 + AxisSteps(nextX - x) + AxisSteps(nextY - y);
            x = nextX; y = nextY;
        }
        steps += AxisSteps(-x) + AxisSteps(-y); // Automatic return to takeoff origin.
        if (steps > 128)
            throw new BusinessRuleException("Lộ trình Tello vượt quá 128 bước, tính cả bước tự động quay về điểm xuất phát.");
    }

    private static bool Centimeters(decimal value) => value * 100 == decimal.Truncate(value * 100);
    private static int AxisSteps(decimal delta)
    {
        var distance = Math.Abs(delta);
        if (distance is > 0 and < 0.2m)
            throw new BusinessRuleException("Mỗi chuyển động khác 0 trên một trục của lộ trình Tello phải dài ít nhất 0,2 mét, kể cả khi quay về điểm xuất phát.");
        // Firmware splits at 1m and redistributes a final segment shorter than 0.2m.
        return (int)decimal.Ceiling(distance);
    }
}

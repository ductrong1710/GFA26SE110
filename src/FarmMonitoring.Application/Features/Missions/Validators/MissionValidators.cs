using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Missions;

public sealed class WaypointValidator : AbstractValidator<WaypointRequest>
{
    public WaypointValidator()
    {
        RuleFor(x => x.SequenceNo).GreaterThan(0);
        RuleFor(x => x.Latitude).InclusiveBetween(-90m, 90m);
        RuleFor(x => x.Longitude).InclusiveBetween(-180m, 180m);
        RuleFor(x => x.LocalX).InclusiveBetween(-9999999.999m, 9999999.999m);
        RuleFor(x => x.LocalY).InclusiveBetween(-9999999.999m, 9999999.999m);
        RuleFor(x => x.AltitudeM).InclusiveBetween(0m, 9999999.999m);
        RuleFor(x => x.ActionType).MaximumLength(50);
        RuleFor(x => x.PlannedHoldSeconds).GreaterThanOrEqualTo(0);
        RuleFor(x => x).Must(x => x.Latitude.HasValue == x.Longitude.HasValue && x.LocalX.HasValue == x.LocalY.HasValue
            && (x.Latitude.HasValue || x.LocalX.HasValue)).WithMessage("Cung cấp đủ một cặp tọa độ GPS hoặc tọa độ cục bộ.");
    }
}

public sealed class MissionValidator : AbstractValidator<MissionRequest>
{
    public MissionValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.ExecutionMode).Must(x => Enum.GetNames<MissionExecutionMode>().Contains(x))
            .WithMessage("Chế độ thực hiện nhiệm vụ không hợp lệ.");
        When(x => x.ExecutionMode == "GROUND_COLLECTION", () =>
        {
            RuleFor(x => x.UavId).Null().WithMessage("Nhiệm vụ mặt đất không gán UAV.");
            RuleFor(x => x.GatewayId).NotNull();
            RuleFor(x => x.Waypoints).Must(x => x is { Length: 0 }).WithMessage("Nhiệm vụ mặt đất không có điểm bay.");
            RuleFor(x => x.TargetAssignments).Null().WithMessage("Nhiệm vụ mặt đất dùng SensorNodeIds, không gán điểm bay.");
            RuleFor(x => x.SensorNodeIds).NotEmpty();
        });
        RuleFor(x => x.ZoneId).GreaterThan(0);
        RuleFor(x => x.Purpose).MaximumLength(2000);
        RuleFor(x => x.FarmId).GreaterThan(0);
        RuleFor(x => x.UavId).GreaterThan(0);
        RuleFor(x => x.GatewayId).GreaterThan(0);
        RuleFor(x => x.OperatorNotes).MaximumLength(10000);
        RuleFor(x => x.SensorNodeIds).Must(x => x is null || (x.Length <= 1000 && x.All(id => id > 0) && x.Distinct().Count() == x.Length))
            .WithMessage("Cung cấp tối đa 1.000 mã cảm biến dương, không trùng nhau.");
        RuleFor(x => x.TargetAssignments).Must(x => x is null || (x.Length <= 1000 && x.All(t => t is not null && t.SensorNodeId > 0 && t.SequenceNo > 0 && t.WaypointSequenceNo > 0)
            && x.Select(t => t.SensorNodeId).Distinct().Count() == x.Length && x.Select(t => t.SequenceNo).Distinct().Count() == x.Length))
            .WithMessage("Phân công mục tiêu cần mã cảm biến dương và số thứ tự mục tiêu dương, không trùng nhau.");
        RuleFor(x => x).Must(x => x.TargetAssignments is null || x.TargetAssignments.All(t => t is not null && x.Waypoints is not null && x.Waypoints.Any(w => w is not null && w.SequenceNo == t.WaypointSequenceNo)))
            .WithMessage("Mỗi phân công mục tiêu phải tham chiếu số thứ tự điểm hành trình đã gửi.");
        RuleFor(x => x).Must(x => x.TargetAssignments is null || x.SensorNodeIds is null ||
            (x.TargetAssignments.All(t => t is not null) && x.SensorNodeIds.ToHashSet().SetEquals(x.TargetAssignments.Select(t => t.SensorNodeId))))
            .WithMessage("Khi gửi cả hai trường, SensorNodeIds và TargetAssignments phải chỉ cùng các cảm biến.");
        RuleFor(x => x.Waypoints).NotNull().Must(x => x is null || (x.Length <= 1000 && x.All(w => w is not null) && x.Select(w => w.SequenceNo).Distinct().Count() == x.Length))
            .WithMessage("Cung cấp tối đa 1.000 điểm hành trình với số thứ tự không trùng nhau.");
        RuleForEach(x => x.Waypoints).SetValidator(new WaypointValidator());
        RuleFor(x => x).Must(x => x.ScheduledStartAt.HasValue == x.ScheduledEndAt.HasValue)
            .WithMessage("Cung cấp cả thời điểm bắt đầu và kết thúc theo lịch.");
        RuleFor(x => x).Must(x => !x.ScheduledStartAt.HasValue || x.ScheduledEndAt > x.ScheduledStartAt)
            .WithMessage("Thời điểm kết thúc theo lịch phải sau thời điểm bắt đầu.");
    }
}
public sealed class ScheduleMissionValidator : AbstractValidator<ScheduleMissionRequest>
{
    public ScheduleMissionValidator()
    {
        RuleFor(x => x.ScheduledStartAt).NotEmpty();
        RuleFor(x => x.ScheduledEndAt).GreaterThan(x => x.ScheduledStartAt);
    }
}
public sealed class MissionActionValidator : AbstractValidator<MissionActionRequest>
{
    public MissionActionValidator()
    {
        RuleFor(x => x.OperatorNotes).MaximumLength(10000);
        RuleFor(x => x.FailureReason).MaximumLength(10000);
        RuleFor(x => x.Note).MaximumLength(10000);
        RuleFor(x => x.Reason).MaximumLength(10000);
    }
}
public sealed class MissionQueryValidator : AbstractValidator<MissionQuery>
{
    public MissionQueryValidator()
    {
        Include(new PageQueryValidator());
        RuleFor(x => x.FarmId).GreaterThan(0);
        RuleFor(x => x.UavId).GreaterThan(0);
        RuleFor(x => x.GatewayId).GreaterThan(0);
        RuleFor(x => x.Status).Must(x => x is null || Enum.GetNames<MissionStatus>().Contains(x)).WithMessage("Trạng thái nhiệm vụ không hợp lệ.");
        RuleFor(x => x).Must(x => !x.ScheduledFrom.HasValue || !x.ScheduledTo.HasValue || x.ScheduledTo >= x.ScheduledFrom)
            .WithMessage("Khoảng thời gian theo lịch không hợp lệ.");
    }
}

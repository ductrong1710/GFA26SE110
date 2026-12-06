namespace FarmMonitoring.Application.Features.Installations;

public static class InstallationCompletionScope
{
    public static FieldShortage[] CalculateShortages(FieldRequirement[] requirements, FieldDevice[] devices) =>
        requirements.Select(line =>
        {
            var passed = devices.Where(device => device.LineId == line.LineId && device.ZoneId == line.ZoneId &&
                    device.TypeId == line.TypeId && device.Sku == line.Sku && device.EquipmentScope == line.EquipmentScope &&
                    device.Passed && device.PositionConfirmed)
                .DistinctBy(device => (Point: device.ProposedPointKey, Serial: device.ProposedPointKey is null ? device.SerialId : 0))
                .Count();
            var count = Math.Min(line.Quantity, passed);
            return new FieldShortage(line.LineId, line.ZoneId, line.TypeId, line.Name, line.Sku, line.Quantity, count,
                line.Quantity - count);
        }).ToArray();
}

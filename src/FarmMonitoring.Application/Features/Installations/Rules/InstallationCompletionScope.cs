namespace FarmMonitoring.Application.Features.Installations;

public static class InstallationCompletionScope
{
    // Test evidence is independent of the physical scope. A healthy installed serial
    // stays at the farm even when the entire flight/configuration fails.
    public static FieldShortage[] CalculateShortages(FieldRequirement[] requirements, FieldDevice[] devices,
        FieldFaultView[] faults)
    {
        var faultySerials = faults.Select(f => f.SerialId).ToHashSet();
        return requirements.Select(line =>
        {
            var retained = devices.Where(device => device.LineId == line.LineId && device.ZoneId == line.ZoneId &&
                    device.TypeId == line.TypeId && device.Sku == line.Sku && device.EquipmentScope == line.EquipmentScope &&
                    device.PositionConfirmed && !faultySerials.Contains(device.SerialId))
                .DistinctBy(device => device.SerialId).ToArray();
            var kept = Math.Min(line.Quantity, retained.Length);
            var passed = Math.Min(kept, retained.Count(device => device.Passed));
            var missing = line.Quantity - kept;
            // Faults already replaced by an issued spare are not replacement requests.
            var replacement = Math.Min(missing, faults.Where(f => f.LineId == line.LineId && f.ZoneId == line.ZoneId &&
                    f.TypeId == line.TypeId && f.Sku == line.Sku && f.ReplacementSerial == null)
                .DistinctBy(f => f.SerialId).Count());
            return new FieldShortage(line.LineId, line.ZoneId, line.TypeId, line.Name, line.Sku, line.Quantity,
                passed, missing, kept, replacement);
        }).ToArray();
    }
}

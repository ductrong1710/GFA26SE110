using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.UnitTests;

public sealed class InstallationCompletionScopeTests
{
    private static readonly FieldRequirement Requirement = new(7, 12, 5, "Cảm biến đất", "SOIL-A", TypeId: 31);

    [Fact]
    public void CountsOnlyInstalledPassingDevicesOnTheApprovedLineAndCountsOneReplacementPerPosition()
    {
        var position = Guid.NewGuid();
        var devices = new[]
        {
            Device(1), Device(2), Device(3),
            Device(4) with { ProposedPointKey = position, Passed = false },
            Device(5) with { Passed = false },
            Device(6) with { ProposedPointKey = position },
            Device(7) with { ProposedPointKey = position },
            Device(8) with { ZoneId = 99 },
            Device(9) with { Sku = "SOIL-B" },
            Device(10) with { PositionConfirmed = false },
            Device(11) with { LineId = 8 },
            Device(12) with { TypeId = 32 },
            Device(13) with { EquipmentScope = "FARM" },
            Device(6) with { ProposedPointKey = position }
        };

        var row = Assert.Single(InstallationCompletionScope.CalculateShortages([Requirement], devices));
        Assert.Equal(new FieldShortage(7, 12, 31, "Cảm biến đất", "SOIL-A", 5, 4, 1), row);
    }

    [Fact]
    public void PreservesSkuWithoutIssuedSerialsAndClampsSurplus()
    {
        var empty = Assert.Single(InstallationCompletionScope.CalculateShortages([Requirement], []));
        Assert.Equal(31, empty.TypeId);
        Assert.Equal(5, empty.Missing);
        var surplus = Assert.Single(InstallationCompletionScope.CalculateShortages([Requirement with { Quantity = 1 }], [Device(1), Device(2)]));
        Assert.Equal(1, surplus.Passed);
        Assert.Equal(0, surplus.Missing);
    }

    private static FieldDevice Device(int serial) => new(serial, Requirement.LineId, Requirement.ZoneId, Requirement.TypeId,
        Requirement.Sku, Requirement.Name, $"SOIL-{serial}", [], null, 10, 106, true, [], null, PositionConfirmed: true);
}

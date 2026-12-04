using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.IntegrationTests;

internal static class MigrationCheckpoint
{
    // These migrations enter the chain before the historical local checkpoints.
    private static readonly string[] AddedByMf02AndB1 =
    [
        "20261119160021_Mf02AssetsAndUavServices",
        "20261128121000_PreserveGatewayHardwareTypes",
        "20261128122510_NormalizeGatewayTypes"
    ];

    public static async Task AssertAppliedAsync(AppDbContext db, int originalLocalCount)
    {
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(originalLocalCount + AddedByMf02AndB1.Length, applied.Length);
        foreach (var migration in AddedByMf02AndB1)
            Assert.Contains(migration, applied);
    }
}

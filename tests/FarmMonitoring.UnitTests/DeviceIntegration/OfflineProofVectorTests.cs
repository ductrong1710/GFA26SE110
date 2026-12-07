using System.Globalization;
using System.Text.Json;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Infrastructure.Authentication;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.UnitTests;

public sealed class OfflineProofVectorTests
{
    [Fact]
    public void Python_reference_vectors_match_the_actual_backend_signer()
    {
        var crypto = new OfflineSyncCryptography(Options.Create(new JwtOptions { SecretKey = "fixture-only-not-a-production-key" }));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "offline-proof-vectors.json")));
        Assert.Equal(6, doc.RootElement.GetArrayLength());
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            string Text(string key) => row.GetProperty(key).GetString()!;
            var input = new OfflineProofInput(Guid.Parse(Text("grantId")), row.GetProperty("gatewayId").GetInt32(),
                row.GetProperty("missionId").GetInt32(), Guid.Parse(Text("bootSessionId")),
                row.GetProperty("elapsedMilliseconds").GetInt64(), row.GetProperty("observedRoundTripMilliseconds").GetInt32(),
                Text("sensorNodeCode"), Text("channelCode"), Text("sourceRecordKey"),
                decimal.Parse(Text("value"), CultureInfo.InvariantCulture), DateTimeOffset.Parse(Text("measuredAt"), CultureInfo.InvariantCulture));
            Assert.Equal(Text("proof"), crypto.SignProof(Text("proofKey"), input));
            Assert.True(crypto.VerifyProof(Text("proofKey"), input, Text("proof")));
            Assert.False(crypto.VerifyProof(Text("proofKey"), input with { Value = input.Value + 1 }, Text("proof")));
        }
    }
}

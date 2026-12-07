using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public sealed class LegacyOfflineHashTests
{
    [Fact]
    public async Task Exact_pre_evidence_batch_retries_without_disabling_hash_collision_checks()
    {
        var record = new SyncRecordRequest("node", "temperature", "node-1", JsonSerializer.SerializeToElement(20),
            "2026-12-01T00:00:00Z", "2026-12-01T00:00:01Z", "VALID");
        var request = new SyncRequest("legacy-batch", null, [record], null);
        var legacy = JsonNode.Parse(JsonSerializer.Serialize(request))!;
        legacy["Records"]![0]!.AsObject().Remove("OfflineEvidence");
        var response = new SyncResponse("legacy-batch", 1, 0, 0,
            [new(0, "node-1", SyncOutcomeStatuses.Accepted, null)], []);
        var batch = new SyncBatch { GatewayId = 1, BatchKey = request.BatchKey, Status = SyncBatchStatuses.Completed,
            PayloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacy.ToJsonString()))),
            ResponseJson = JsonSerializer.Serialize(response) };
        var originalHash = batch.PayloadHash;
        var repo = SyncRetryTests.Proxy<ISyncRepository>((method, _) => method.Name switch
        {
            "FindBatchAsync" => Task.FromResult<SyncBatch?>(batch),
            "SaveAsync" => Task.CompletedTask,
            _ => throw new InvalidOperationException("A completed retry must not ingest again: " + method.Name)
        });
        var missions = SyncRetryTests.Proxy<IMissionRepository>((method, args) => method.Name switch
        {
            "InTransactionAsync" => ((Delegate)args[0]!).DynamicInvoke(),
            "LockGatewayAsync" => Task.FromResult<Gateway?>(new Gateway { Id = 1, IsActive = true, GatewayType = GatewayTypes.Uav }),
            _ => throw new InvalidOperationException(method.Name)
        });
        var service = new SyncService(repo, missions, null!, null!, null!, new SyncValidator(), TimeProvider.System, null!);
        Assert.Equal(JsonSerializer.Serialize(response), JsonSerializer.Serialize(await service.SynchronizeAsync(1, 1, request, default)));
        Assert.Equal(originalHash, batch.PayloadHash);
        await Assert.ThrowsAsync<ConflictException>(() => service.SynchronizeAsync(1, 1,
            request with { Records = [record with { Value = JsonSerializer.SerializeToElement(21) }] }, default));
        await Assert.ThrowsAsync<ConflictException>(() => service.SynchronizeAsync(1, 1,
            request with { Records = [record with { SensorInstanceCode = "new-instance" }] }, default));
        await Assert.ThrowsAsync<ConflictException>(() => service.SynchronizeAsync(1, 1,
            request with { Records = [record with { OfflineEvidence = new(Guid.NewGuid(), Guid.NewGuid(), "token", 1, 1, "proof") }] }, default));
    }
}

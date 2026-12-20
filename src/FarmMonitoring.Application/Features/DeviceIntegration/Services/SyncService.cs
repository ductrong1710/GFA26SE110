using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Rentals;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Sync;

public sealed class SyncService(ISyncRepository repository, IMissionRepository missions,
    IGatewaySensorRegistrationRepository registrations, GatewaySensorRegistrationService registrationService,
    IRentalEntitlementService entitlements, IValidator<SyncRequest> validator, TimeProvider clock, AlertService alerts,
    OfflineCollectionService? offline = null)
{
    public async Task<SyncResponse> SynchronizeAsync(int gatewayId, int authenticatedGateway, SyncRequest request, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Danh tính bộ thu không khớp với đường dẫn.");
        await validator.ValidateAndThrowAsync(request, ct);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        return await missions.InTransactionAsync(async () =>
        {
            Mission? mission = null;
            if (request.MissionId is int missionId)
            {
                mission = await missions.FindAsync(missionId, true, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
                if (mission.GatewayId != gatewayId) throw new AccessDeniedException("Bộ thu không được gán cho nhiệm vụ này.");
                if (mission.UavId is int uavId) await missions.LockUavAsync(uavId, ct);
            }
            var gateway = await missions.LockGatewayAsync(gatewayId, ct);
            if (gateway is not { IsActive: true }) throw new AccessDeniedException("Bộ thu đã ngừng hoạt động.");
            if (gateway.GatewayType != GatewayTypes.Uav)
                throw new AccessDeniedException("Đồng bộ dữ liệu vận hành cần bộ thu UAV.");
            if (mission?.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION)
                GroundMissionRules.RequireRevision(mission, request.PlanRevision);
            var previous = await repository.FindBatchAsync(gatewayId, request.BatchKey, ct);
            SyncResponse? savedResponse = null;
            if (previous is not null)
            {
                if (previous.PayloadHash != hash && !MatchesPreEvidenceHash(request, previous.PayloadHash))
                    throw new ConflictException("Mã lô đã được dùng cho nội dung khác.");
                savedResponse = JsonSerializer.Deserialize<SyncResponse>(previous.ResponseJson)!;
                if (previous.Status == SyncBatchStatuses.Completed)
                {
                    gateway.LastSeenAt = clock.GetUtcNow();
                    await repository.SaveAsync(ct);
                    return savedResponse;
                }
            }
            if (mission?.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION &&
                (mission.Status is not (MissionStatus.RUNNING or MissionStatus.FAILED or MissionStatus.CANCELLED) || mission.StartedAt is null))
                throw new BusinessRuleException("Nhiệm vụ mặt đất chưa được bắt đầu hoặc không còn nhận dữ liệu mới.");
            if (mission is { Status: MissionStatus.PENDING } || mission is { Status: MissionStatus.SCHEDULED } &&
                (mission.RentalRetrievalId != null || request.Records.Any(x => x?.OfflineEvidence is null)))
                throw new BusinessRuleException("Chỉ được thu thập khi nhiệm vụ đã bắt đầu.");
            var now = clock.GetUtcNow();
            if (mission?.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION)
                await missions.EnsureRentalAsync(mission, now, ct);
            IReadOnlyList<CollectionTargetResponse> authorizedTargets = [];
            var containsOfflineEvidence = request.Records.Any(x => x?.OfflineEvidence is not null);
            var needsCurrentTargets = !containsOfflineEvidence || request.Records.Any(x => x?.OfflineEvidence is null) ||
                (request.CollectionResults?.Length ?? 0) > 0 || (request.UnresolvedRecords?.Length ?? 0) > 0;
            if (needsCurrentTargets)
            {
                try { authorizedTargets = await registrationService.AuthorizedTargetsAsync(gatewayId, gatewayId, ct); }
                catch (AccessDeniedException) when (containsOfflineEvidence)
                {
                    // Historical offline records still use the grant's frozen registration scope.
                    // Normal and empty batches retain the established gateway-entitlement denial.
                }
            }
            var targetByNode = authorizedTargets.ToDictionary(x => x.SensorNodeId);
            var registeredNodeIds = targetByNode.Keys.ToHashSet();
            var channelEntitlements = new Dictionary<(int ChannelId, DateTimeOffset CollectedAt), OfflineEntitlementSnapshot?>();
            gateway.LastSeenAt = now;
            var locked = await repository.LockSensorsAsync(request.Records.Select(x => x?.SensorNodeCode)
                .Concat((request.UnresolvedRecords ?? []).Select(x => x?.SensorNodeCode))
                .Where(code => code is { Length: > 0 and <= 100 } && SafeText(code)).Select(code => code!).Distinct().ToArray(), ct);
            var channels = locked.Channels.ToDictionary(x => (x.SensorNode.DeviceCode, x.ChannelCode));
            var readingKeys = new HashSet<(int ChannelId, string Key)>();
            for (var index = 0; index < request.Records.Length; index++)
            {
                if (savedResponse?.Records[index] is { Status: not SyncOutcomeStatuses.Rejected }) continue;
                if (request.Records[index] is { SensorNodeCode: { } node, ChannelCode: { } code, SourceRecordKey: { } key } &&
                    ValidSourceKey(key) && channels.TryGetValue((node, code), out var channel))
                    readingKeys.Add((channel.Id, key));
            }
            Dictionary<(int, string), SensorReading> readings = readingKeys.Count == 0
                ? [] : await repository.FindReadingsAsync(readingKeys, ct);
            var outcomes = new List<SyncRecordOutcome>();
            for (var index = 0; index < request.Records.Length; index++)
            {
                var outcome = savedResponse?.Records[index] is { Status: not SyncOutcomeStatuses.Rejected } saved
                    ? saved : await ProcessRecord(index, request.Records[index], channels, readings, mission, targetByNode,
                        registrations, entitlements, channelEntitlements, gatewayId, now, ct);
                outcomes.Add(outcome);
                if (mission is { Status: MissionStatus.SCHEDULED } && outcome is { Status: SyncOutcomeStatuses.Accepted, Disposition: null } &&
                    request.Records[index]?.OfflineEvidence is not null &&
                    ParseTime(request.Records[index]?.CollectedAt, out var firstCollectedAt))
                {
                    StartScheduledMission(missions, mission, gatewayId, firstCollectedAt, now);
                }
            }
            var attempts = mission is null ? [] : (await repository.AttemptsAsync(mission.Id, ct)).ToList();
            var collection = new List<CollectionOutcome>();
            for (var index = 0; index < (request.CollectionResults?.Length ?? 0); index++)
                collection.Add(savedResponse?.CollectionResults[index] is { Status: not SyncOutcomeStatuses.Rejected } saved
                    ? saved : await ProcessAttempt(index, request.CollectionResults![index], mission!, registeredNodeIds, gatewayId, now, attempts, ct));
            var nodes = locked.Nodes.ToDictionary(x => x.DeviceCode);
            var archiveKeys = new HashSet<(int NodeId, string Key)>();
            for (var index = 0; index < (request.UnresolvedRecords?.Length ?? 0); index++)
            {
                if (savedResponse?.UnresolvedRecords?.ElementAtOrDefault(index) is { Status: not SyncOutcomeStatuses.Rejected }) continue;
                if (request.UnresolvedRecords![index] is { SensorNodeCode: { } code, SourceRecordKey: { } key } &&
                    ValidSourceKey(key) && nodes.TryGetValue(code, out var node))
                    archiveKeys.Add((node.Id, key));
            }
            Dictionary<(int, string), ArchivedSensorRecord> archived = archiveKeys.Count == 0
                ? [] : await repository.FindArchivedAsync(archiveKeys, ct);
            var unresolved = new List<SyncRecordOutcome>();
            for (var index = 0; index < (request.UnresolvedRecords?.Length ?? 0); index++)
                unresolved.Add(savedResponse?.UnresolvedRecords?.ElementAtOrDefault(index) is { Status: not SyncOutcomeStatuses.Rejected } saved
                    ? saved : ProcessUnresolved(index, request.UnresolvedRecords![index], nodes, archived, mission, targetByNode, gatewayId, now));
            var response = new SyncResponse(request.BatchKey, outcomes.Count(x => x.Status == SyncOutcomeStatuses.Accepted), outcomes.Count(x => x.Status == SyncOutcomeStatuses.Duplicate),
                outcomes.Count(x => x.Status == SyncOutcomeStatuses.Rejected), outcomes, collection, unresolved);
            var batch = previous ?? new SyncBatch
            {
                GatewayId = gatewayId, MissionId = request.MissionId, BatchKey = request.BatchKey, PayloadHash = hash,
                StartedAt = now
            };
            batch.RecordCount = outcomes.Count + unresolved.Count; batch.AcceptedCount = response.Accepted;
            batch.AcceptedCount += unresolved.Count(x => x.Status == SyncOutcomeStatuses.Accepted);
            batch.DuplicateCount = response.Duplicates + unresolved.Count(x => x.Status == SyncOutcomeStatuses.Duplicate);
            batch.RejectedCount = response.Rejected + unresolved.Count(x => x.Status == SyncOutcomeStatuses.Rejected);
            batch.Status = batch.RejectedCount == 0 && collection.All(x => x.Status != SyncOutcomeStatuses.Rejected) ? SyncBatchStatuses.Completed : SyncBatchStatuses.Partial;
            batch.CompletedAt = clock.GetUtcNow(); batch.ResponseJson = JsonSerializer.Serialize(response);
            if (previous is null) repository.AddBatch(batch);
            if (mission is not null && collection.Any(x => x.Status == SyncOutcomeStatuses.Accepted &&
                (savedResponse is null || savedResponse.CollectionResults[x.Index].Status == SyncOutcomeStatuses.Rejected)))
                missions.AddLog(new MissionLog { MissionId = mission.Id, GatewayId = gatewayId, LogType = "SYNC", Message = $"Lô {request.BatchKey} đã tiếp nhận {response.Accepted} số đo.", CreatedAt = now });
            await repository.SaveAsync(ct);
            return response;
        }, ct);
    }

    private SyncRecordOutcome ProcessUnresolved(int index, UnresolvedRecordRequest? request,
        IReadOnlyDictionary<string, SensorNode> nodes, Dictionary<(int, string), ArchivedSensorRecord> archived,
        Mission? mission, IReadOnlyDictionary<int, CollectionTargetResponse> targetByNode, int gatewayId, DateTimeOffset now)
    {
        SyncRecordOutcome Reject(string error) => new(index, SafeText(request?.SourceRecordKey) ? request?.SourceRecordKey : null, SyncOutcomeStatuses.Rejected, error);
        if (request is null || string.IsNullOrWhiteSpace(request.SensorNodeCode) || request.SensorNodeCode.Length > 100 ||
            string.IsNullOrWhiteSpace(request.SourceRecordKey) || request.SourceRecordKey.Length > 150 ||
            !SafeText(request.SensorNodeCode) || !SafeText(request.SourceRecordKey) || request.Payload is not { ValueKind: JsonValueKind.Object } p)
            return Reject("Cần cảm biến hợp lệ, mã nguồn bản ghi và nội dung đối tượng ban đầu.");
        if (mission?.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION)
        {
            // Archived records retain the original sensor payload; collection time is supplied separately.
            if (!ParseTime(request.CollectedAt, out var archivedCollectedAt) || archivedCollectedAt > now.AddMinutes(5) || !GroundMissionRules.CanAcceptCollection(mission, archivedCollectedAt))
                return Reject("Thời điểm thu thập bản ghi chưa xử lý nằm ngoài nhiệm vụ mặt đất.");
        }
        var version = p.TryGetProperty("schemaVersion", out var schema) ? schema.ValueKind == JsonValueKind.Number && schema.TryGetInt32(out var v) ? v : 0 : 1;
        if (version is not (1 or 2) || p.GetRawText().Length > (version == 2 ? 16384 : 4096) || HasUnsupportedJsonText(p) || !p.TryGetProperty("deviceCode", out var device) || device.ValueKind != JsonValueKind.String || device.GetString() != request.SensorNodeCode ||
            !p.TryGetProperty("recordId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != request.SourceRecordKey ||
            !p.TryGetProperty("sequence", out var seq) || seq.ValueKind != JsonValueKind.Number || !seq.TryGetUInt32(out var sequence) || sequence == 0 || request.SourceRecordKey != $"{request.SensorNodeCode}-{sequence}")
            return Reject("Mã định danh bản ghi gốc không hợp lệ.");
        if (!nodes.TryGetValue(request.SensorNodeCode, out var node) || !node.IsActive) return Reject("Cảm biến phải tồn tại và đang hoạt động.");
        if (!CanCollect(node, mission, targetByNode)) return Reject("Cảm biến nằm ngoài phạm vi thuê đã đăng ký hiện tại của bộ thu.");
        if (version == 2)
        {
            if (!p.TryGetProperty("measurements", out var points) || points.ValueKind != JsonValueKind.Array || points.GetArrayLength() is < 1 or > 32)
                return Reject("Cần có số đo động hợp lệ.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var point in points.EnumerateArray())
            {
                if (point.ValueKind != JsonValueKind.Object ||
                    !point.TryGetProperty("channelCode", out var code) || code.ValueKind != JsonValueKind.String ||
                    !point.TryGetProperty("sensorInstanceCode", out var instance) || instance.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(instance.GetString()) || !seen.Add(code.GetString()!) ||
                    !(targetByNode[node.Id].Channels ?? []).Any(x => x.ChannelCode == code.GetString() && x.SensorInstanceCode == instance.GetString()))
                    return Reject("Số đo động nằm ngoài phạm vi kênh được phép.");
                if (!point.TryGetProperty("qualityStatus", out var quality) || quality.ValueKind != JsonValueKind.String ||
                    !point.TryGetProperty("value", out var value) ||
                    !(quality.GetString() == "SENSOR_ERROR" && value.ValueKind == JsonValueKind.Null ||
                      quality.GetString() == "VALID" && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var numeric) &&
                      numeric is >= -999999999999.999999m and <= 999999999999.999999m))
                    return Reject("Chất lượng và giá trị số đo động không khớp.");
            }
        }
        if (archived.TryGetValue((node.Id, request.SourceRecordKey), out var existing))
            return existing.MissionId == mission?.Id && JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(existing.PayloadJson), p)
                ? new(index, request.SourceRecordKey, SyncOutcomeStatuses.Duplicate, null) : Reject("Mã bản ghi nguồn đã liên kết với dữ liệu lưu trữ khác.");
        var record = new ArchivedSensorRecord { SensorNodeId = node.Id, GatewayId = gatewayId, MissionId = mission?.Id,
            SourceRecordKey = request.SourceRecordKey, PayloadJson = p.GetRawText(), ReceivedAt = now };
        repository.AddArchived(record);
        archived.Add((node.Id, request.SourceRecordKey), record);
        return new(index, request.SourceRecordKey, SyncOutcomeStatuses.Accepted, null);
    }

    private async Task<SyncRecordOutcome> ProcessRecord(int index, SyncRecordRequest? request,
        IReadOnlyDictionary<(string, string), SensorChannel> channels, Dictionary<(int, string), SensorReading> readings,
        Mission? mission, IReadOnlyDictionary<int, CollectionTargetResponse> targetByNode,
        IGatewaySensorRegistrationRepository registrations, IRentalEntitlementService entitlements,
        IDictionary<(int ChannelId, DateTimeOffset CollectedAt), OfflineEntitlementSnapshot?> channelEntitlements,
        int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        SyncRecordOutcome Rejected(string error) => new(index, SafeText(request?.SourceRecordKey) ? request?.SourceRecordKey : null, SyncOutcomeStatuses.Rejected, error);
        if (request is null) return Rejected("Cần cung cấp bản ghi.");
        if (!SafeText(request.SensorNodeCode) || !SafeText(request.ChannelCode) || !SafeText(request.SourceRecordKey) || !SafeText(request.QualityStatus) || !SafeText(request.SensorInstanceCode))
            return Rejected("Bản ghi chứa ký tự văn bản không được hỗ trợ.");
        if (request.SensorInstanceCode is not null && (string.IsNullOrWhiteSpace(request.SensorInstanceCode) || request.SensorInstanceCode.Length > 150))
            return Rejected("Cần mã phiên bản cảm biến hợp lệ.");
        if (string.IsNullOrWhiteSpace(request.SensorNodeCode) || request.SensorNodeCode.Length > 100 || string.IsNullOrWhiteSpace(request.ChannelCode) || request.ChannelCode.Length > 100
            || string.IsNullOrWhiteSpace(request.SourceRecordKey) || request.SourceRecordKey.Length > 150) return Rejected("Cần mã cảm biến, mã kênh và mã bản ghi nguồn hợp lệ.");
        if (request.Value is not { ValueKind: JsonValueKind.Number } number || !number.TryGetDecimal(out var value) || value is < -999999999999.999999m or > 999999999999.999999m)
            return Rejected("Giá trị phải là số trong phạm vi lưu trữ được hỗ trợ.");
        if (!ParseTime(request.MeasuredAt, out var measured) || !ParseTime(request.CollectedAt, out var submittedCollected) ||
            measured > submittedCollected || request.OfflineEvidence is null && submittedCollected > now.AddMinutes(5))
            return Rejected("Thời điểm đo và thu thập phải hợp lệ và đúng thứ tự.");
        if (mission?.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION &&
            (request.OfflineEvidence is not null || !GroundMissionRules.CanAcceptCollection(mission, submittedCollected)))
            return Rejected("Nhiệm vụ mặt đất cần thu thập trực tuyến trong khoảng thời gian đã bắt đầu.");
        if (request.QualityStatus?.Length > 50) return Rejected("Trạng thái chất lượng quá dài.");
        if (!channels.TryGetValue((request.SensorNodeCode, request.ChannelCode), out var channel)) return Rejected("Không tìm thấy cảm biến hoặc kênh.");
        if (request.OfflineEvidence is null && (!channel.IsActive || !channel.SensorNode.IsActive)) return Rejected("Cảm biến và kênh phải đang hoạt động.");
        DateTimeOffset collected = submittedCollected;
        OfflineEvidenceDecision? offlineDecision = null;
        OfflineEntitlementSnapshot? verifiedEntitlement;
        if (request.OfflineEvidence is { } evidence)
        {
            if (offline is null || mission is null)
                return Rejected("Minh chứng cấp quyền ngoại tuyến phải gắn với mục tiêu đã đăng ký của nhiệm vụ.");
            offlineDecision = await offline.VerifyEvidenceAsync(new(gatewayId, mission.Id, channel.Id,
                channel.SensorNodeId, channel.SensorNode.DeviceCode, channel.ChannelCode, channel.SensorNode.ZoneId,
                channel.SensorNode.Zone.FarmId, null, value, measured, submittedCollected,
                request.SourceRecordKey, evidence), ct);
            if (!offlineDecision.Allowed || offlineDecision.CollectedAt is null)
                return Rejected(offlineDecision.ReasonCode);
            collected = offlineDecision.CollectedAt.Value;
            verifiedEntitlement = offlineDecision.Entitlement;
        }
        else
        {
            if (!CanCollect(channel.SensorNode, mission, targetByNode)) return Rejected("Cảm biến nằm ngoài phạm vi thuê đã đăng ký hiện tại của bộ thu.");
            var key = (channel.Id, submittedCollected);
            if (!channelEntitlements.TryGetValue(key, out verifiedEntitlement))
            {
                var target = targetByNode[channel.SensorNodeId];
                foreach (var ownerId in await registrations.FarmOwnerIdsAsync(target.FarmId, ct))
                {
                    var decision = await entitlements.AuthorizeAsync(new(target.FarmId, ownerId,
                        RentalEntitlementResource.SensorChannel, channel.Id, target.ZoneId, submittedCollected), ct);
                    if (!decision.Allowed || decision.EffectiveFrom is not { } starts || decision.EffectiveUntil is not { } ends ||
                        submittedCollected < starts || submittedCollected >= ends) continue;
                    verifiedEntitlement = new(channel.Id, target.FarmId, target.ZoneId, ownerId, decision.Source?.ToString() ?? "UNKNOWN",
                        decision.ContractId, decision.SetupId, decision.SerialId, starts, ends,
                        decision.SensorInstanceCode ?? channel.SensorNode.SerialNumber, decision.SensorInstanceCode);
                    break;
                }
                channelEntitlements[key] = verifiedEntitlement;
            }
            if (verifiedEntitlement is null) return Rejected("Kênh cảm biến không có quyền thuê vận hành tại thời điểm thu thập.");
        }
        value = decimal.Round(value, 6, MidpointRounding.AwayFromZero);
        if (verifiedEntitlement is null) return Rejected("Chưa có thông tin nguồn gốc quyền thuê tại thời điểm đó.");
        if (request.SensorInstanceCode is not null && request.SensorInstanceCode != verifiedEntitlement.SensorInstanceCode)
            return Rejected("Phiên bản cảm biến không khớp với kênh được cấp quyền.");
        if (readings.TryGetValue((channel.Id, request.SourceRecordKey), out var existing))
        {
            var review = existing.TimeReview;
            var disposition = review is { Approved: null } ? SyncRecordOutcome.PendingTimeReview :
                review is { Approved: false } ? SyncRecordOutcome.ExcludedAfterReview : null;
            return (existing.Purpose == SensorReadingPurpose.Operational || existing.Purpose == SensorReadingPurpose.PendingTimeReview) &&
                (review is null || offlineDecision?.GrantId == existing.OfflineGrantId && offlineDecision is not null) &&
                existing.InstallationJobId is null && existing.Value == value && existing.MeasuredAt == measured &&
                (review?.OriginalCollectedAt ?? existing.CollectedAt) == collected && existing.MissionId == mission?.Id &&
                existing.HistoricalFarmId == verifiedEntitlement.FarmId &&
                existing.HistoricalZoneId == verifiedEntitlement.ZoneId &&
                existing.HistoricalOwnerId == verifiedEntitlement.OwnerId &&
                (request.SensorInstanceCode is null || existing.HistoricalSensorSerial == request.SensorInstanceCode &&
                    existing.HistoricalSetupId == verifiedEntitlement.SetupId && existing.HistoricalSerialId == verifiedEntitlement.SerialId) &&
                (offlineDecision is null || existing.OfflineGrantId == offlineDecision.GrantId &&
                    existing.CollectionElapsedMilliseconds == request.OfflineEvidence!.ElapsedMilliseconds &&
                    existing.TimeProofHash == offlineDecision.ProofHash)
                && existing.QualityStatus == request.QualityStatus
                ? new(index, request.SourceRecordKey, SyncOutcomeStatuses.Duplicate, null, disposition) : Rejected("Mã bản ghi nguồn đã liên kết với dữ liệu khác.");
        }
        var reading = new SensorReading
        {
            SensorChannelId = channel.Id, GatewayId = gatewayId, MissionId = mission?.Id, SourceRecordKey = request.SourceRecordKey,
            Purpose = SensorReadingPurpose.Operational,
            Value = value, MeasuredAt = measured, CollectedAt = collected, ReceivedAt = now, QualityStatus = request.QualityStatus,
            OfflineGrantId = offlineDecision?.GrantId,
            CollectionElapsedMilliseconds = offlineDecision is null ? null : request.OfflineEvidence!.ElapsedMilliseconds,
            TimeUncertaintyMilliseconds = offlineDecision?.TimeUncertaintyMilliseconds,
            TimeVerificationStatus = offlineDecision is null ? "CLIENT_REPORTED" : "OFFLINE_GRANT_HMAC",
            TimeProofHash = offlineDecision?.ProofHash,
            HistoricalFarmId = verifiedEntitlement.FarmId,
            HistoricalZoneId = verifiedEntitlement.ZoneId,
            HistoricalOwnerId = verifiedEntitlement.OwnerId,
            HistoricalSensorNodeId = channel.SensorNodeId,
            HistoricalSensorSerial = verifiedEntitlement.SensorSerial ?? channel.SensorNode.SerialNumber,
            HistoricalChannelCode = channel.ChannelCode,
            HistoricalContractId = verifiedEntitlement.ContractId,
            HistoricalSetupId = verifiedEntitlement.SetupId,
            HistoricalSerialId = verifiedEntitlement.SerialId,
            HistoricalEntitlementSource = verifiedEntitlement.Source,
            HistoricalEntitlementStartsAt = verifiedEntitlement.ValidFrom,
            HistoricalEntitlementEndsAt = verifiedEntitlement.ValidUntil
        };
        if (offlineDecision?.ReviewRemovalAt is { } cutoff)
        {
            reading.Purpose = SensorReadingPurpose.PendingTimeReview;
            reading.IsValid = false;
            reading.TimeReview = new SerialTimeReview
            {
                RemovedAt = cutoff, OriginalCollectedAt = collected,
                ObservedRoundTripMilliseconds = request.OfflineEvidence!.ObservedRoundTripMilliseconds,
                Proof = request.OfflineEvidence.Proof
            };
        }
        repository.AddReading(reading);
        readings.Add((channel.Id, request.SourceRecordKey), reading);
        if (reading.Purpose == SensorReadingPurpose.PendingTimeReview)
            return new(index, request.SourceRecordKey, SyncOutcomeStatuses.Accepted, null, SyncRecordOutcome.PendingTimeReview);
        await alerts.EvaluateReadingAsync(reading, ct);
        return new(index, request.SourceRecordKey, SyncOutcomeStatuses.Accepted, null);
    }

    internal static void StartScheduledMission(IMissionRepository missions, Mission mission, int gatewayId,
        DateTimeOffset collectedAt, DateTimeOffset now)
    {
        if (mission.Status != MissionStatus.SCHEDULED) return;
        mission.Status = MissionStatus.RUNNING;
        mission.StartedAt = collectedAt;
        mission.UpdatedAt = now;
        missions.AddLog(new MissionLog { MissionId = mission.Id, GatewayId = gatewayId, LogType = "OFFLINE_SYNC_START",
            Message = "Thời điểm bắt đầu nhiệm vụ đã được xác nhận bằng bản ghi ngoại tuyến có chữ ký hợp lệ.", CreatedAt = now });
    }

    private static bool CanCollect(SensorNode node, Mission? mission,
        IReadOnlyDictionary<int, CollectionTargetResponse> targetByNode) =>
        targetByNode.TryGetValue(node.Id, out var target) && target.FarmId == node.Zone.FarmId && target.ZoneId == node.ZoneId &&
        (mission is null || node.Zone.FarmId == mission.FarmId && (mission.ZoneId is null || node.ZoneId == mission.ZoneId) &&
            mission.Targets.Any(missionTarget => missionTarget.SensorNodeId == node.Id));

    private async Task<CollectionOutcome> ProcessAttempt(int index, CollectionResultRequest? request, Mission mission,
        IReadOnlySet<int> registeredNodeIds, int gatewayId,
        DateTimeOffset now, List<CollectionAttempt> attempts, CancellationToken ct)
    {
        CollectionOutcome Rejected(string error) => new(index, request?.SensorNodeId, request?.AttemptNo, SyncOutcomeStatuses.Rejected, error);
        if (request is null) return Rejected("Cần có kết quả thu thập.");
        if (request.AttemptNo <= 0 || request.RecordsReceived < 0 || request.Status is not (CollectionStatuses.Success or CollectionStatuses.Failed or CollectionStatuses.Timeout or CollectionStatuses.Skipped)
            || request.ErrorCode?.Length > 100 || request.ErrorMessage?.Length > 500 || !SafeText(request.ErrorCode) || !SafeText(request.ErrorMessage)) return Rejected("Kết quả thu thập không hợp lệ.");
        var target = mission.Targets.SingleOrDefault(x => x.SensorNodeId == request.SensorNodeId);
        if (target is null || !registeredNodeIds.Contains(target.SensorNodeId) || target.SensorNode.Zone.FarmId != mission.FarmId ||
            mission.ZoneId is int zoneId && target.SensorNode.ZoneId != zoneId)
            return Rejected("Cảm biến hiện không thuộc danh sách mục tiêu đăng ký tại nông trại và khu vực của nhiệm vụ.");
        var started = Normalize(request.StartedAt ?? request.FinishedAt ?? now);
        var finished = Normalize(request.FinishedAt ?? request.StartedAt ?? now);
        if (finished < started || finished > now.AddMinutes(5)) return Rejected("Thời điểm của lần thử không hợp lệ.");
        if (mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION)
        {
            var expiredWithoutAttempt = request.Status == CollectionStatuses.Skipped && request.StartedAt is null &&
                request.ErrorCode == "GROUND_WINDOW_EXPIRED" && request.RecordsReceived == 0 &&
                mission.ScheduledEndAt is { } end && finished >= end;
            if (request.FinishedAt is null || !(expiredWithoutAttempt || request.StartedAt.HasValue && GroundMissionRules.CanAcceptCollection(mission, started)))
                return Rejected("Lần thu thập phải có thời điểm thật nằm trong nhiệm vụ mặt đất.");
            if (request.Status == CollectionStatuses.Success && (request.RecordsReceived == 0 ||
                !await repository.HasOperationalRecordAsync(mission.Id, target.SensorNodeId, ct)))
                return Rejected("Không thể báo thành công khi chưa có số đo cảm biến được chấp nhận.");
        }
        var previous = attempts.SingleOrDefault(x => x.MissionTargetId == target.Id && x.AttemptNo == request.AttemptNo);
        if (previous is not null)
            return previous.Status == request.Status && previous.RecordsReceived == request.RecordsReceived && previous.ErrorCode == request.ErrorCode && previous.ErrorMessage == request.ErrorMessage
                && (!request.StartedAt.HasValue || previous.StartedAt == started) && (!request.FinishedAt.HasValue || previous.FinishedAt == finished)
                ? new(index, request.SensorNodeId, request.AttemptNo, SyncOutcomeStatuses.Duplicate, null) : Rejected("Số thứ tự lần thử đã được dùng cho dữ liệu khác.");
        var attempt = new CollectionAttempt { MissionId = mission.Id, MissionTargetId = target.Id, GatewayId = gatewayId, AttemptNo = request.AttemptNo,
            StartedAt = mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION && request.StartedAt is null ? null : started, FinishedAt = finished, Status = request.Status, RecordsReceived = request.RecordsReceived, ErrorCode = request.ErrorCode, ErrorMessage = request.ErrorMessage };
        repository.AddAttempt(attempt);
        attempts.Add(attempt);
        var newerAttemptExists = attempts.Any(x => x.MissionTargetId == target.Id && x.AttemptNo > request.AttemptNo);
        if (mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION ? !newerAttemptExists :
            target.Status != MissionTargetStatus.COLLECTED && (request.Status == CollectionStatuses.Success || !newerAttemptExists))
            target.Status = request.Status switch { CollectionStatuses.Success => MissionTargetStatus.COLLECTED, CollectionStatuses.Skipped => MissionTargetStatus.SKIPPED, _ => MissionTargetStatus.FAILED };
        return new(index, request.SensorNodeId, request.AttemptNo, SyncOutcomeStatuses.Accepted, null);
    }
    private static bool MatchesPreEvidenceHash(SyncRequest request, string savedHash)
    {
        if (request.Records.Any(x => x?.OfflineEvidence is not null || x?.SensorInstanceCode is not null)) return false;
        // Only the exact pre-OfflineEvidence shape is accepted. Never rewrite an old
        // batch's hash or ignore values, ordering, identities, or unresolved payloads.
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var property in JsonSerializer.SerializeToElement(request).EnumerateObject())
            {
                if (property.Name != nameof(SyncRequest.Records)) { property.WriteTo(writer); continue; }
                writer.WriteStartArray(property.Name);
                foreach (var record in property.Value.EnumerateArray())
                {
                    if (record.ValueKind == JsonValueKind.Null) { writer.WriteNullValue(); continue; }
                    writer.WriteStartObject();
                    foreach (var field in record.EnumerateObject())
                        if (field.Name != nameof(SyncRecordRequest.OfflineEvidence)) field.WriteTo(writer);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())) == savedHash;
    }

    private static bool ParseTime(string? text, out DateTimeOffset value)
    {
        if (!TryParseTimestampWithOffset(text, out value)) return false;
        value = Normalize(value);
        return true;
    }

    internal static bool TryParseTimestampWithOffset(string? text, out DateTimeOffset value)
    {
        value = default;
        return text is not null && text.Contains('T') &&
            (text.EndsWith('Z') || text.Length >= 6 && text[^3] == ':' && text[^6] is '+' or '-') &&
            DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
    private static DateTimeOffset Normalize(DateTimeOffset value) => new(value.UtcTicks - value.UtcTicks % 10, TimeSpan.Zero);
    private static bool HasUnsupportedJsonText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => !SafeText(value.GetString()),
        JsonValueKind.Object => value.EnumerateObject().Any(x => !SafeText(x.Name) || HasUnsupportedJsonText(x.Value)),
        JsonValueKind.Array => value.EnumerateArray().Any(HasUnsupportedJsonText),
        _ => false
    };
    private static bool ValidSourceKey(string key) => key.Length <= 150 && !string.IsNullOrWhiteSpace(key) && SafeText(key);
    private static bool SafeText(string? value) => value is null || !value.Contains('\0');
}

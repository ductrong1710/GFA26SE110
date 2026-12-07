using FarmMonitoring.Domain.Constants;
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
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Gateway identity does not match the route.");
        await validator.ValidateAndThrowAsync(request, ct);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        return await missions.InTransactionAsync(async () =>
        {
            Mission? mission = null;
            if (request.MissionId is int missionId)
            {
                mission = await missions.FindAsync(missionId, true, ct) ?? throw new NotFoundException("Mission not found.");
                if (mission.GatewayId != gatewayId) throw new AccessDeniedException("Gateway is not assigned to this mission.");
                if (mission.UavId is int uavId) await missions.LockUavAsync(uavId, ct);
            }
            var gateway = await missions.LockGatewayAsync(gatewayId, ct);
            if (gateway is not { IsActive: true }) throw new AccessDeniedException("Gateway is inactive.");
            if (gateway.GatewayType != GatewayTypes.Uav)
                throw new AccessDeniedException("Operational sync requires a UAV Gateway.");
            var previous = await repository.FindBatchAsync(gatewayId, request.BatchKey, ct);
            SyncResponse? savedResponse = null;
            if (previous is not null)
            {
                if (previous.PayloadHash != hash && !MatchesPreEvidenceHash(request, previous.PayloadHash))
                    throw new ConflictException("Batch key was already used for a different payload.");
                savedResponse = JsonSerializer.Deserialize<SyncResponse>(previous.ResponseJson)!;
                if (previous.Status == SyncBatchStatuses.Completed)
                {
                    gateway.LastSeenAt = clock.GetUtcNow();
                    await repository.SaveAsync(ct);
                    return savedResponse;
                }
            }
            if (mission is { Status: MissionStatus.PENDING } || mission is { Status: MissionStatus.SCHEDULED } &&
                (mission.RentalRetrievalId != null || request.Records.Any(x => x?.OfflineEvidence is null)))
                throw new BusinessRuleException("Collection requires a mission that has started.");
            var now = clock.GetUtcNow();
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
            var channelEntitlements = new Dictionary<int, OfflineEntitlementSnapshot?>();
            gateway.LastSeenAt = now;
            var channels = await repository.LockChannelsAsync(request.Records.Select(x => x?.SensorNodeCode)
                .Concat((request.UnresolvedRecords ?? []).Select(x => x?.SensorNodeCode))
                .Where(code => code is { Length: > 0 and <= 100 } && SafeText(code)).Select(code => code!).Distinct().ToArray(), ct);
            var outcomes = new List<SyncRecordOutcome>();
            for (var index = 0; index < request.Records.Length; index++)
            {
                var outcome = savedResponse?.Records[index] is { Status: not SyncOutcomeStatuses.Rejected } saved
                    ? saved : await ProcessRecord(index, request.Records[index], channels, mission, targetByNode,
                        registrations, entitlements, channelEntitlements, gatewayId, now, ct);
                outcomes.Add(outcome);
                if (mission is { Status: MissionStatus.SCHEDULED } && outcome.Status == SyncOutcomeStatuses.Accepted &&
                    request.Records[index]?.OfflineEvidence is not null &&
                    ParseTime(request.Records[index]?.CollectedAt, out var firstCollectedAt))
                {
                    mission.Status = MissionStatus.RUNNING;
                    mission.StartedAt = firstCollectedAt;
                    mission.UpdatedAt = now;
                    missions.AddLog(new MissionLog { MissionId = mission.Id, GatewayId = gatewayId, LogType = "OFFLINE_SYNC_START",
                        Message = "Mission start was established by a valid signed offline collection record.", CreatedAt = now });
                }
            }
            var attempts = mission is null ? [] : (await repository.AttemptsAsync(mission.Id, ct)).ToList();
            var collection = (request.CollectionResults ?? []).Select((item, index) =>
                savedResponse?.CollectionResults[index] is { Status: not SyncOutcomeStatuses.Rejected } saved
                    ? saved : ProcessAttempt(index, item, mission!, registeredNodeIds, gatewayId, now, attempts)).ToArray();
            var unresolved = new List<SyncRecordOutcome>();
            for (var index = 0; index < (request.UnresolvedRecords?.Length ?? 0); index++)
                unresolved.Add(savedResponse?.UnresolvedRecords?.ElementAtOrDefault(index) is { Status: not SyncOutcomeStatuses.Rejected } saved
                    ? saved : await ProcessUnresolved(index, request.UnresolvedRecords![index], mission, targetByNode, gatewayId, now, ct));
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
                missions.AddLog(new MissionLog { MissionId = mission.Id, GatewayId = gatewayId, LogType = "SYNC", Message = $"Batch {request.BatchKey}: {response.Accepted} readings accepted.", CreatedAt = now });
            await repository.SaveAsync(ct);
            return response;
        }, ct);
    }

    private async Task<SyncRecordOutcome> ProcessUnresolved(int index, UnresolvedRecordRequest? request,
        Mission? mission, IReadOnlyDictionary<int, CollectionTargetResponse> targetByNode, int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        SyncRecordOutcome Reject(string error) => new(index, SafeText(request?.SourceRecordKey) ? request?.SourceRecordKey : null, SyncOutcomeStatuses.Rejected, error);
        if (request is null || string.IsNullOrWhiteSpace(request.SensorNodeCode) || request.SensorNodeCode.Length > 100 ||
            string.IsNullOrWhiteSpace(request.SourceRecordKey) || request.SourceRecordKey.Length > 150 ||
            !SafeText(request.SensorNodeCode) || !SafeText(request.SourceRecordKey) || request.Payload is not { ValueKind: JsonValueKind.Object } p)
            return Reject("Valid sensor, source key and original object payload required.");
        var version = p.TryGetProperty("schemaVersion", out var schema) ? schema.ValueKind == JsonValueKind.Number && schema.TryGetInt32(out var v) ? v : 0 : 1;
        if (version is not (1 or 2) || p.GetRawText().Length > (version == 2 ? 16384 : 4096) || HasUnsupportedJsonText(p) || !p.TryGetProperty("deviceCode", out var device) || device.ValueKind != JsonValueKind.String || device.GetString() != request.SensorNodeCode ||
            !p.TryGetProperty("recordId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != request.SourceRecordKey ||
            !p.TryGetProperty("sequence", out var seq) || seq.ValueKind != JsonValueKind.Number || !seq.TryGetUInt32(out var sequence) || sequence == 0 || request.SourceRecordKey != $"{request.SensorNodeCode}-{sequence}")
            return Reject("Original record identity is invalid.");
        var node = await repository.FindNodeAsync(request.SensorNodeCode, ct);
        if (node is null || !node.IsActive) return Reject("Sensor must exist and be active.");
        if (!CanCollect(node, mission, targetByNode)) return Reject("Sensor is outside the gateway's current registered rental scope.");
        if (version == 2)
        {
            if (!p.TryGetProperty("measurements", out var points) || points.ValueKind != JsonValueKind.Array || points.GetArrayLength() is < 1 or > 32)
                return Reject("Valid dynamic measurements are required.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var point in points.EnumerateArray())
            {
                if (point.ValueKind != JsonValueKind.Object ||
                    !point.TryGetProperty("channelCode", out var code) || code.ValueKind != JsonValueKind.String ||
                    !point.TryGetProperty("sensorInstanceCode", out var instance) || instance.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(instance.GetString()) || !seen.Add(code.GetString()!) ||
                    !(targetByNode[node.Id].Channels ?? []).Any(x => x.ChannelCode == code.GetString() && x.SensorInstanceCode == instance.GetString()))
                    return Reject("Dynamic measurement is outside the authorized channel instance bindings.");
                if (!point.TryGetProperty("qualityStatus", out var quality) || quality.ValueKind != JsonValueKind.String ||
                    !point.TryGetProperty("value", out var value) ||
                    !(quality.GetString() == "SENSOR_ERROR" && value.ValueKind == JsonValueKind.Null ||
                      quality.GetString() == "VALID" && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var numeric) &&
                      numeric is >= -999999999999.999999m and <= 999999999999.999999m))
                    return Reject("Dynamic measurement quality and value do not match.");
            }
        }
        var existing = await repository.FindArchivedAsync(node.Id, request.SourceRecordKey, ct);
        if (existing is not null)
            return existing.MissionId == mission?.Id && JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(existing.PayloadJson), p)
                ? new(index, request.SourceRecordKey, SyncOutcomeStatuses.Duplicate, null) : Reject("Source record key identifies different archived data.");
        repository.AddArchived(new ArchivedSensorRecord { SensorNodeId = node.Id, GatewayId = gatewayId, MissionId = mission?.Id,
            SourceRecordKey = request.SourceRecordKey, PayloadJson = p.GetRawText(), ReceivedAt = now });
        return new(index, request.SourceRecordKey, SyncOutcomeStatuses.Accepted, null);
    }

    private async Task<SyncRecordOutcome> ProcessRecord(int index, SyncRecordRequest? request, IReadOnlyList<SensorChannel> channels,
        Mission? mission, IReadOnlyDictionary<int, CollectionTargetResponse> targetByNode,
        IGatewaySensorRegistrationRepository registrations, IRentalEntitlementService entitlements,
        IDictionary<int, OfflineEntitlementSnapshot?> channelEntitlements, int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        SyncRecordOutcome Rejected(string error) => new(index, SafeText(request?.SourceRecordKey) ? request?.SourceRecordKey : null, SyncOutcomeStatuses.Rejected, error);
        if (request is null) return Rejected("Record is required.");
        if (!SafeText(request.SensorNodeCode) || !SafeText(request.ChannelCode) || !SafeText(request.SourceRecordKey) || !SafeText(request.QualityStatus) || !SafeText(request.SensorInstanceCode))
            return Rejected("Record contains an unsupported text character.");
        if (request.SensorInstanceCode is not null && (string.IsNullOrWhiteSpace(request.SensorInstanceCode) || request.SensorInstanceCode.Length > 150))
            return Rejected("Valid sensor instance code is required.");
        if (string.IsNullOrWhiteSpace(request.SensorNodeCode) || request.SensorNodeCode.Length > 100 || string.IsNullOrWhiteSpace(request.ChannelCode) || request.ChannelCode.Length > 100
            || string.IsNullOrWhiteSpace(request.SourceRecordKey) || request.SourceRecordKey.Length > 150) return Rejected("Valid sensor, channel and source record keys are required.");
        if (request.Value is not { ValueKind: JsonValueKind.Number } number || !number.TryGetDecimal(out var value) || value is < -999999999999.999999m or > 999999999999.999999m)
            return Rejected("Value must be a number within the supported storage range.");
        if (!ParseTime(request.MeasuredAt, out var measured) || !ParseTime(request.CollectedAt, out var submittedCollected) ||
            measured > submittedCollected || request.OfflineEvidence is null && submittedCollected > now.AddMinutes(5))
            return Rejected("Valid measurement and collection timestamps in chronological order are required.");
        if (request.QualityStatus?.Length > 50) return Rejected("Quality status is too long.");
        var channel = channels.SingleOrDefault(x => x.SensorNode.DeviceCode == request.SensorNodeCode && x.ChannelCode == request.ChannelCode);
        if (channel is null) return Rejected("Unknown sensor or channel.");
        if (request.OfflineEvidence is null && (!channel.IsActive || !channel.SensorNode.IsActive)) return Rejected("Sensor and channel must be active.");
        DateTimeOffset collected = submittedCollected;
        OfflineEvidenceDecision? offlineDecision = null;
        if (request.OfflineEvidence is { } evidence)
        {
            if (offline is null || mission is null)
                return Rejected("Offline grant evidence requires a registered Mission target.");
            offlineDecision = await offline.VerifyEvidenceAsync(new(gatewayId, mission.Id, channel.Id,
                channel.SensorNodeId, channel.SensorNode.DeviceCode, channel.ChannelCode, channel.SensorNode.ZoneId,
                channel.SensorNode.Zone.FarmId, null, value, measured, submittedCollected,
                request.SourceRecordKey, evidence), ct);
            if (!offlineDecision.Allowed || offlineDecision.CollectedAt is null)
                return Rejected(offlineDecision.ReasonCode);
            collected = offlineDecision.CollectedAt.Value;
        }
        else
        {
            if (!CanCollect(channel.SensorNode, mission, targetByNode)) return Rejected("Sensor is outside the gateway's current registered rental scope.");
            if (!channelEntitlements.TryGetValue(channel.Id, out var provenance))
            {
                var target = targetByNode[channel.SensorNodeId];
                foreach (var ownerId in await registrations.FarmOwnerIdsAsync(target.FarmId, ct))
                {
                    var decision = await entitlements.AuthorizeAsync(new(target.FarmId, ownerId,
                        RentalEntitlementResource.SensorChannel, channel.Id, target.ZoneId, submittedCollected), ct);
                    if (!decision.Allowed || decision.EffectiveFrom is not { } starts || decision.EffectiveUntil is not { } ends ||
                        submittedCollected < starts || submittedCollected >= ends) continue;
                    provenance = new(channel.Id, target.FarmId, target.ZoneId, ownerId, decision.Source?.ToString() ?? "UNKNOWN",
                        decision.ContractId, decision.SetupId, decision.SerialId, starts, ends,
                        decision.SensorInstanceCode ?? channel.SensorNode.SerialNumber, decision.SensorInstanceCode);
                    break;
                }
                channelEntitlements[channel.Id] = provenance;
            }
            if (provenance is null) return Rejected("Sensor channel has no operational rental entitlement at the collection time.");
        }
        value = decimal.Round(value, 6, MidpointRounding.AwayFromZero);
        channelEntitlements.TryGetValue(channel.Id, out var onlineEntitlement);
        var verifiedEntitlement = offlineDecision?.Entitlement ?? onlineEntitlement;
        if (verifiedEntitlement is null) return Rejected("Historical entitlement provenance is unavailable.");
        if (request.SensorInstanceCode is not null && request.SensorInstanceCode != verifiedEntitlement.SensorInstanceCode)
            return Rejected("Sensor instance does not match the authorized channel binding.");
        var existing = await repository.FindReadingAsync(channel.Id, request.SourceRecordKey, ct);
        if (existing is not null)
            return existing.Purpose == SensorReadingPurpose.Operational && existing.InstallationJobId is null &&
                existing.Value == value && existing.MeasuredAt == measured && existing.CollectedAt == collected && existing.MissionId == mission?.Id &&
                existing.HistoricalFarmId == verifiedEntitlement.FarmId &&
                existing.HistoricalZoneId == verifiedEntitlement.ZoneId &&
                existing.HistoricalOwnerId == verifiedEntitlement.OwnerId &&
                (request.SensorInstanceCode is null || existing.HistoricalSensorSerial == request.SensorInstanceCode &&
                    existing.HistoricalSetupId == verifiedEntitlement.SetupId && existing.HistoricalSerialId == verifiedEntitlement.SerialId) &&
                (offlineDecision is null || existing.OfflineGrantId == offlineDecision.GrantId &&
                    existing.CollectionElapsedMilliseconds == request.OfflineEvidence!.ElapsedMilliseconds &&
                    existing.TimeProofHash == offlineDecision.ProofHash)
                && existing.QualityStatus == request.QualityStatus
                ? new(index, request.SourceRecordKey, SyncOutcomeStatuses.Duplicate, null) : Rejected("Source record key already identifies different data.");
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
        repository.AddReading(reading);
        await alerts.EvaluateReadingAsync(reading, ct);
        return new(index, request.SourceRecordKey, SyncOutcomeStatuses.Accepted, null);
    }

    private static bool CanCollect(SensorNode node, Mission? mission,
        IReadOnlyDictionary<int, CollectionTargetResponse> targetByNode) =>
        targetByNode.TryGetValue(node.Id, out var target) && target.FarmId == node.Zone.FarmId && target.ZoneId == node.ZoneId &&
        (mission is null || node.Zone.FarmId == mission.FarmId && (mission.ZoneId is null || node.ZoneId == mission.ZoneId) &&
            mission.Targets.Any(missionTarget => missionTarget.SensorNodeId == node.Id));

    private CollectionOutcome ProcessAttempt(int index, CollectionResultRequest? request, Mission mission,
        IReadOnlySet<int> registeredNodeIds, int gatewayId,
        DateTimeOffset now, List<CollectionAttempt> attempts)
    {
        CollectionOutcome Rejected(string error) => new(index, request?.SensorNodeId, request?.AttemptNo, SyncOutcomeStatuses.Rejected, error);
        if (request is null) return Rejected("Collection result is required.");
        if (request.AttemptNo <= 0 || request.RecordsReceived < 0 || request.Status is not (CollectionStatuses.Success or CollectionStatuses.Failed or CollectionStatuses.Timeout or CollectionStatuses.Skipped)
            || request.ErrorCode?.Length > 100 || request.ErrorMessage?.Length > 500 || !SafeText(request.ErrorCode) || !SafeText(request.ErrorMessage)) return Rejected("Invalid collection outcome.");
        var target = mission.Targets.SingleOrDefault(x => x.SensorNodeId == request.SensorNodeId);
        if (target is null || !registeredNodeIds.Contains(target.SensorNodeId) || target.SensorNode.Zone.FarmId != mission.FarmId ||
            mission.ZoneId is int zoneId && target.SensorNode.ZoneId != zoneId)
            return Rejected("Sensor is not a currently registered target in the mission farm and zone.");
        var started = Normalize(request.StartedAt ?? request.FinishedAt ?? now);
        var finished = Normalize(request.FinishedAt ?? request.StartedAt ?? now);
        if (finished < started || finished > now.AddMinutes(5)) return Rejected("Invalid attempt timestamps.");
        var previous = attempts.SingleOrDefault(x => x.MissionTargetId == target.Id && x.AttemptNo == request.AttemptNo);
        if (previous is not null)
            return previous.Status == request.Status && previous.RecordsReceived == request.RecordsReceived && previous.ErrorCode == request.ErrorCode && previous.ErrorMessage == request.ErrorMessage
                && (!request.StartedAt.HasValue || previous.StartedAt == started) && (!request.FinishedAt.HasValue || previous.FinishedAt == finished)
                ? new(index, request.SensorNodeId, request.AttemptNo, SyncOutcomeStatuses.Duplicate, null) : Rejected("Attempt number already identifies different data.");
        var attempt = new CollectionAttempt { MissionId = mission.Id, MissionTargetId = target.Id, GatewayId = gatewayId, AttemptNo = request.AttemptNo,
            StartedAt = started, FinishedAt = finished, Status = request.Status, RecordsReceived = request.RecordsReceived, ErrorCode = request.ErrorCode, ErrorMessage = request.ErrorMessage };
        repository.AddAttempt(attempt);
        attempts.Add(attempt);
        if (target.Status != MissionTargetStatus.COLLECTED && (request.Status == CollectionStatuses.Success || !attempts.Any(x => x.MissionTargetId == target.Id && x.AttemptNo > request.AttemptNo)))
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
        value = default;
        if (text is null || !text.Contains('T') || !(text.EndsWith('Z') || (text.Length >= 6 && text[^3] == ':' && text[^6] is '+' or '-'))
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        value = Normalize(parsed);
        return true;
    }
    private static DateTimeOffset Normalize(DateTimeOffset value) => new(value.UtcTicks - value.UtcTicks % 10, TimeSpan.Zero);
    private static bool HasUnsupportedJsonText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => !SafeText(value.GetString()),
        JsonValueKind.Object => value.EnumerateObject().Any(x => !SafeText(x.Name) || HasUnsupportedJsonText(x.Value)),
        JsonValueKind.Array => value.EnumerateArray().Any(HasUnsupportedJsonText),
        _ => false
    };
    private static bool SafeText(string? value) => value is null || !value.Contains('\0');
}

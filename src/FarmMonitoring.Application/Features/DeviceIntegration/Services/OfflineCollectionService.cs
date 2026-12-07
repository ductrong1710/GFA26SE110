using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Sync;

public sealed class OfflineCollectionService(IOfflineCollectionRepository repository,
    IMissionRepository missions, ISyncRepository syncRepository,
    IGatewaySensorRegistrationRepository registrations, GatewaySensorRegistrationService registrationService,
    IRentalEntitlementService entitlements, IOfflineSyncCryptography cryptography, TimeProvider clock)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GatewayTimeAnchorResponse> CreateTimeAnchorAsync(int gatewayId, int authenticatedGateway,
        GatewayTimeAnchorRequest request, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Gateway identity does not match the route.");
        if (request.BootSessionId == Guid.Empty) throw new ValidationException("A non-empty boot session identifier is required.");
        if (!await repository.IsGatewayActiveUavAsync(gatewayId, ct)) throw new AccessDeniedException("An active UAV Gateway is required.");
        var received = Normalize(clock.GetUtcNow());
        var sent = Normalize(clock.GetUtcNow());
        var claims = new OfflineTimeAnchorClaims(Guid.NewGuid(), gatewayId, request.BootSessionId,
            received, sent, sent.AddMinutes(2));
        var token = cryptography.SignTimeAnchor(claims);
        return new(token, claims.AnchorId, gatewayId, request.BootSessionId, received, sent, claims.ExpiresAt);
    }

    public Task<OfflineGrantResponse> IssueGrantAsync(int gatewayId, int authenticatedGateway,
        OfflineGrantRequest request, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Gateway identity does not match the route.");
        if (!cryptography.TryReadTimeAnchor(request.TimeAnchorToken, out var anchor) || anchor.GatewayId != gatewayId)
            throw new AccessDeniedException("A valid Gateway time anchor is required.");
        var now = Normalize(clock.GetUtcNow());
        if (anchor.BootSessionId == Guid.Empty || anchor.ServerSentAt > now || now >= anchor.ExpiresAt ||
            now - anchor.ServerSentAt > TimeSpan.FromMinutes(2))
            throw new AccessDeniedException("The time anchor is expired or not yet valid.");

        return missions.InTransactionAsync(async () =>
        {
            var mission = await missions.FindAsync(request.MissionId, true, ct)
                ?? throw new NotFoundException("Mission not found.");
            var launchExpires = MissionLaunchRules.ExpiresAt(mission);
            if (mission.GatewayId != gatewayId || mission.RentalRetrievalId != null || mission.Status != MissionStatus.SCHEDULED ||
                mission.LaunchApprovedAt is null || string.IsNullOrWhiteSpace(mission.LaunchSession) ||
                mission.LaunchConsumedAt is not null || mission.ScheduledStartAt is null ||
                mission.ScheduledEndAt is null || launchExpires is null || now >= launchExpires ||
                mission.LaunchReadyAt is null || mission.LaunchReadyAt < now.AddSeconds(-30) || mission.LaunchReadyAt > now ||
                MissionLaunchRules.State(mission, now) is not ("WAITING_FOR_TIME" or "READY_TO_START"))
                throw new AccessDeniedException("Offline collection requires the current, owner-approved Mission launch session.");
            if (mission.Targets.Count == 0 || !await repository.IsGatewayActiveUavAsync(gatewayId, ct))
                throw new BusinessRuleException("An active UAV Gateway and at least one Mission target are required.");

            var authorizedTargets = await registrationService.AuthorizedTargetsAsync(gatewayId, gatewayId, ct);
            var targetByNode = authorizedTargets.Where(x => x.FarmId == mission.FarmId)
                .Where(x => mission.Targets.Any(t => t.SensorNodeId == x.SensorNodeId))
                .ToDictionary(x => x.SensorNodeId);
            if (targetByNode.Count != mission.Targets.Count)
                throw new AccessDeniedException("Every Mission target must have a current registered and rented Sensor Gateway.");

            var targetCodes = targetByNode.Values.Select(x => x.SensorNodeCode).Distinct().ToArray();
            var channels = await syncRepository.LockChannelsAsync(targetCodes, ct);
            var farm = await missions.GetFarmAsync(mission.FarmId, ct)
                ?? throw new NotFoundException("Mission farm not found.");
            if (!farm.IsActive) throw new AccessDeniedException("Mission farm is inactive.");
            var owners = await registrations.FarmOwnerIdsAsync(mission.FarmId, ct);
            if (owners.Length == 0) throw new AccessDeniedException("Mission farm has no active owner.");

            var scopes = new List<OfflineChannelScope>();
            var entitlementSnapshots = new List<OfflineEntitlementSnapshot>();
            foreach (var target in targetByNode.Values.OrderBy(x => x.SensorNodeId))
            {
                var link = await registrations.FindActiveAsync(gatewayId, target.SensorGatewayId, ct);
                if (link is null || link.SensorNodeId != target.SensorNodeId || link.FarmId != mission.FarmId || link.ZoneId != target.ZoneId)
                    throw new AccessDeniedException("The Sensor Gateway registration changed while preparing the offline grant.");

                foreach (var channel in channels.Where(x => x.SensorNodeId == target.SensorNodeId).OrderBy(x => x.Id))
                {
                    if (!channel.IsActive || !channel.SensorNode.IsActive) continue;
                    foreach (var ownerId in owners)
                    {
                        var gatewayDecision = await entitlements.AuthorizeAsync(new(mission.FarmId, ownerId,
                            RentalEntitlementResource.UavGateway, gatewayId, null, now), ct);
                        var sensorGatewayDecision = await entitlements.AuthorizeAsync(new(mission.FarmId, ownerId,
                            RentalEntitlementResource.SensorGateway, target.SensorGatewayId, target.ZoneId, now), ct);
                        var nodeDecision = await entitlements.AuthorizeAsync(new(mission.FarmId, ownerId,
                            RentalEntitlementResource.SensorNode, target.SensorNodeId, target.ZoneId, now), ct);
                        var channelDecision = await entitlements.AuthorizeAsync(new(mission.FarmId, ownerId,
                            RentalEntitlementResource.SensorChannel, channel.Id, target.ZoneId, now), ct);
                        if (!(gatewayDecision.Allowed && sensorGatewayDecision.Allowed && nodeDecision.Allowed && channelDecision.Allowed)) continue;

                        var validFrom = Max(mission.ScheduledStartAt.Value,
                            gatewayDecision.EffectiveFrom, sensorGatewayDecision.EffectiveFrom,
                            nodeDecision.EffectiveFrom, channelDecision.EffectiveFrom);
                        var validUntil = Min(now.AddHours(24), mission.ScheduledEndAt.Value,
                            gatewayDecision.EffectiveUntil, sensorGatewayDecision.EffectiveUntil,
                            nodeDecision.EffectiveUntil, channelDecision.EffectiveUntil);
                        if (validFrom >= validUntil || now >= validUntil) continue;
                        scopes.Add(new(target.SensorGatewayId, target.SensorNodeId, target.SensorNodeCode,
                            channel.Id, channel.ChannelCode, target.FarmId, target.ZoneId, link.Id,
                            link.RegisteredAt, link.RevokedAt, validFrom, validUntil, channelDecision.SensorInstanceCode));
                        entitlementSnapshots.Add(new(channel.Id, target.FarmId, target.ZoneId, ownerId,
                            channelDecision.Source?.ToString() ?? "UNKNOWN", channelDecision.ContractId,
                            channelDecision.SetupId, channelDecision.SerialId, validFrom, validUntil,
                            channelDecision.SensorInstanceCode ?? channel.SensorNode.SerialNumber, channelDecision.SensorInstanceCode));
                        break;
                    }
                }
            }
            if (scopes.Count == 0) throw new AccessDeniedException("No Mission SensorChannel has a current Operational rental entitlement.");

            var scopeJson = JsonSerializer.Serialize(scopes, JsonOptions);
            var entitlementSnapshotJson = JsonSerializer.Serialize(entitlementSnapshots, JsonOptions);
            var grant = await repository.FindForSessionAsync(gatewayId, mission.Id, anchor.BootSessionId, anchor.AnchorId, ct);
            if (grant is null)
            {
                grant = new OfflineCollectionGrant
                {
                    Id = Guid.NewGuid(), GatewayId = gatewayId, MissionId = mission.Id, FarmId = mission.FarmId,
                    BootSessionId = anchor.BootSessionId, TimeAnchorId = anchor.AnchorId,
                    AnchorServerReceivedAt = anchor.ServerReceivedAt, AnchorServerSentAt = anchor.ServerSentAt,
                    AnchorUtc = Midpoint(anchor.ServerReceivedAt, anchor.ServerSentAt), IssuedAt = now,
                    ExpiresAt = scopes.Max(x => x.ValidUntil), PlanRevision = mission.PlanRevision,
                    LaunchSession = mission.LaunchSession!, ScopeJson = scopeJson,
                    EntitlementSnapshotJson = entitlementSnapshotJson,
                    KeyNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                };
                await repository.AddAsync(grant, ct);
                await repository.SaveAsync(ct);
            }
            else if (grant.ScopeJson != scopeJson || grant.EntitlementSnapshotJson != entitlementSnapshotJson)
            {
                throw new ConflictException("This boot session and time anchor already have an immutable offline grant with a different scope.");
            }
            return ToResponse(grant);
        }, ct);
    }

    public async Task<OfflineGrantResponse> RecoverGrantAsync(int gatewayId, int authenticatedGateway,
        Guid grantId, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Gateway identity does not match the route.");
        var grant = await repository.FindAsync(grantId, ct) ?? throw new NotFoundException("Offline grant not found.");
        if (grant.GatewayId != gatewayId) throw new AccessDeniedException("Offline grant belongs to another Gateway.");
        var mission = await missions.FindAsync(grant.MissionId, false, ct);
        var current = mission is not null && mission.GatewayId == gatewayId && mission.FarmId == grant.FarmId &&
            mission.PlanRevision == grant.PlanRevision && mission.LaunchSession == grant.LaunchSession &&
            mission.CompletedAt is null && mission.Status is MissionStatus.SCHEDULED or MissionStatus.RUNNING &&
            await repository.IsGatewayActiveUavAsync(gatewayId, ct);
        // Recovery still returns immutable evidence for delayed uploads. This flag
        // describes only whether the current grant may authorize NEW collection.
        var response = ToResponse(grant);
        return response with { CollectionAllowed = response.CollectionAllowed && current };
    }

    public async Task<OfflineEvidenceDecision> VerifyEvidenceAsync(OfflineEvidenceContext input, CancellationToken ct)
    {
        var evidence = input.Evidence;
        if (!cryptography.TryReadGrant(evidence.GrantToken, out var claims)) return Reject("INVALID_GRANT_SIGNATURE");
        var grant = await repository.FindAsync(claims.GrantId, ct);
        if (grant is null) return Reject("GRANT_NOT_FOUND");
        var scopes = JsonSerializer.Deserialize<OfflineChannelScope[]>(grant.ScopeJson, JsonOptions) ?? [];
        var entitlementSnapshots = JsonSerializer.Deserialize<OfflineEntitlementSnapshot[]>(grant.EntitlementSnapshotJson, JsonOptions) ?? [];
        var scopeHash = ScopeHash(grant.ScopeJson, grant.EntitlementSnapshotJson);
        if (claims.GatewayId != input.GatewayId || claims.MissionId != input.MissionId ||
            claims.BootSessionId != grant.BootSessionId || claims.TimeAnchorId != grant.TimeAnchorId ||
            claims.AnchorServerReceivedAt != grant.AnchorServerReceivedAt || claims.AnchorServerSentAt != grant.AnchorServerSentAt ||
            claims.GrantId != grant.Id || claims.PlanRevision != grant.PlanRevision || claims.LaunchSession != grant.LaunchSession ||
            claims.IssuedAt != grant.IssuedAt || claims.ExpiresAt != grant.ExpiresAt ||
            claims.AnchorUtc != grant.AnchorUtc || claims.KeyNonce != grant.KeyNonce || claims.ScopeHash != scopeHash ||
            grant.GatewayId != input.GatewayId || grant.MissionId != input.MissionId)
            return Reject("GRANT_SCOPE_MISMATCH");
        if (evidence.ElapsedMilliseconds < 0 || evidence.ElapsedMilliseconds > 7L * 24 * 60 * 60 * 1000 ||
            evidence.ObservedRoundTripMilliseconds is < 1 or > 30_000)
            return Reject("INVALID_MONOTONIC_EVIDENCE");
        if (evidence.BootSessionId != grant.BootSessionId || evidence.TimeAnchorId != grant.TimeAnchorId)
            return Reject("BOOT_SESSION_OR_ANCHOR_MISMATCH");

        var scope = scopes.SingleOrDefault(x => x.SensorChannelId == input.SensorChannelId &&
            x.SensorNodeId == input.SensorNodeId && x.SensorNodeCode == input.SensorNodeCode &&
            x.ChannelCode == input.ChannelCode &&
            (input.SensorGatewayId is null || x.SensorGatewayId == input.SensorGatewayId));
        if (scope is null) return Reject("CHANNEL_OUTSIDE_GRANT");
        var entitlement = entitlementSnapshots.SingleOrDefault(x => x.SensorChannelId == scope.SensorChannelId &&
            x.FarmId == scope.FarmId && x.ZoneId == scope.ZoneId && x.ValidFrom == scope.ValidFrom && x.ValidUntil == scope.ValidUntil);
        if (entitlement is null) return Reject("GRANT_ENTITLEMENT_SNAPSHOT_MISSING");

        var collectedAt = Normalize(grant.AnchorUtc.AddMilliseconds(evidence.ElapsedMilliseconds));
        if (Math.Abs((collectedAt - input.SubmittedCollectedAt).Ticks) > 10) return Reject("COLLECTED_AT_DOES_NOT_MATCH_ANCHOR");
        var serverProcessingMs = (int)Math.Ceiling((grant.AnchorServerSentAt - grant.AnchorServerReceivedAt).TotalMilliseconds);
        var uncertaintyMs = Math.Max(100, (evidence.ObservedRoundTripMilliseconds - serverProcessingMs) / 2 + 100);
        var lower = collectedAt.AddMilliseconds(-uncertaintyMs);
        var upper = collectedAt.AddMilliseconds(uncertaintyMs);
        if (lower < scope.ValidFrom || upper >= scope.ValidUntil || collectedAt >= grant.ExpiresAt ||
            upper > Normalize(clock.GetUtcNow()).AddSeconds(5))
            return Reject("COLLECTION_TIME_OUTSIDE_GRANT");
        var proofKey = cryptography.DeriveProofKey(grant.Id, grant.KeyNonce);
        var proofInput = new OfflineProofInput(grant.Id, input.GatewayId, input.MissionId,
            grant.BootSessionId, evidence.ElapsedMilliseconds, evidence.ObservedRoundTripMilliseconds,
            input.SensorNodeCode, input.ChannelCode, input.SourceRecordKey, input.Value, input.MeasuredAt);
        if (!cryptography.VerifyProof(proofKey, proofInput, evidence.Proof)) return Reject("INVALID_RECORD_PROOF");
        if (grant.RevokedAt is { } grantRevokedAt && collectedAt >= grantRevokedAt)
            return Reject("GRANT_REVOKED_BEFORE_COLLECTION");
        var scopeRevocations = JsonSerializer.Deserialize<OfflineScopeRevocation[]>(grant.ScopeRevocationsJson, JsonOptions) ?? [];
        if (scopeRevocations.Any(x => x.RegistrationId == scope.RegistrationId && collectedAt >= x.RevokedAt))
            return Reject("REGISTRATION_REVOKED_BEFORE_COLLECTION");
        if (!await repository.IsRegistrationValidAtAsync(scope.RegistrationId, input.GatewayId,
                scope.SensorGatewayId, scope.SensorNodeId, collectedAt, ct))
            return Reject("REGISTRATION_NOT_VALID_AT_COLLECTION");
        var mission = await missions.FindAsync(input.MissionId, false, ct);
        if (mission is null || mission.FarmId != grant.FarmId || mission.GatewayId != grant.GatewayId ||
            mission.PlanRevision != grant.PlanRevision || mission.LaunchSession != grant.LaunchSession ||
            (mission.CompletedAt is { } completedAt && collectedAt >= completedAt))
            return Reject("MISSION_SCOPE_CHANGED");

        var proofHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(evidence.Proof)));
        return new(true, "OFFLINE_GRANT_PROOF_VALID", collectedAt, proofHash, grant.Id, uncertaintyMs, entitlement);
    }

    private OfflineGrantResponse ToResponse(OfflineCollectionGrant grant)
    {
        var scopes = JsonSerializer.Deserialize<OfflineChannelScope[]>(grant.ScopeJson, JsonOptions) ?? [];
        var claims = new OfflineGrantClaims(grant.Id, grant.GatewayId, grant.MissionId, grant.FarmId,
            grant.BootSessionId, grant.TimeAnchorId, grant.AnchorServerReceivedAt, grant.AnchorServerSentAt,
            grant.AnchorUtc, grant.IssuedAt, grant.ExpiresAt,
            grant.PlanRevision, grant.LaunchSession,
            ScopeHash(grant.ScopeJson, grant.EntitlementSnapshotJson), grant.KeyNonce);
        return new(cryptography.SignGrant(claims), cryptography.DeriveProofKey(grant.Id, grant.KeyNonce),
            grant.Id, grant.GatewayId, grant.MissionId, grant.FarmId, grant.BootSessionId,
            grant.TimeAnchorId, grant.AnchorServerReceivedAt, grant.AnchorServerSentAt, grant.AnchorUtc,
            grant.IssuedAt, grant.ExpiresAt, grant.PlanRevision,
            grant.LaunchSession, scopes, grant.RevokedAt,
            JsonSerializer.Deserialize<OfflineScopeRevocation[]>(grant.ScopeRevocationsJson, JsonOptions) ?? [],
            grant.RevokedAt is null && clock.GetUtcNow() < grant.ExpiresAt);
    }

    private static OfflineEvidenceDecision Reject(string reason) => new(false, reason);
    private static DateTimeOffset Normalize(DateTimeOffset value) => new(value.UtcTicks - value.UtcTicks % 10, TimeSpan.Zero);
    private static string ScopeHash(string scopeJson, string entitlementJson) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(scopeJson + "\n" + entitlementJson)));
    private static DateTimeOffset Midpoint(DateTimeOffset left, DateTimeOffset right) => Normalize(left.AddTicks((right - left).Ticks / 2));
    private static DateTimeOffset Max(DateTimeOffset seed, params DateTimeOffset?[] values) =>
        values.Where(x => x.HasValue).Select(x => x!.Value).Append(seed).Max();
    private static DateTimeOffset Min(DateTimeOffset seed, params DateTimeOffset?[] values) =>
        values.Where(x => x.HasValue).Select(x => x!.Value).Append(seed).Min();
}

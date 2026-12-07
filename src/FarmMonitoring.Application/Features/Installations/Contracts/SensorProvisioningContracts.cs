using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record SensorProvisioningOffer(int ConfigurationId, int JobId, int Version, string PayloadHash,
    string PayloadJson, string Status, string ErrorCode, DateTimeOffset? AcknowledgedAt);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SensorProvisioningAck(int Version, string PayloadHash, int SensorGatewayId, int SensorNodeId,
    string Status, string? ErrorCode);

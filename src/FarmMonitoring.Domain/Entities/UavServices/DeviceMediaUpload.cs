namespace FarmMonitoring.Domain.Entities;

public sealed class DeviceMediaUpload
{
    public int Id { get; set; }
    public int GatewayId { get; set; }
    public int MissionId { get; set; }
    public int ServiceId { get; set; }
    public int PlanRevision { get; set; }
    public string ClientMediaId { get; set; } = "";
    public string ManifestJson { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long TotalBytes { get; set; }
    public long UploadedBytes { get; set; }
    public int? VideoId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class DeviceMediaChunk
{
    public int UploadId { get; set; }
    public long Offset { get; set; }
    public byte[] Content { get; set; } = [];
    public string Sha256 { get; set; } = "";
}

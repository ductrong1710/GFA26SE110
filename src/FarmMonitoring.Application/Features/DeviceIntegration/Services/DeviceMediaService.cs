using System.Security.Cryptography;
using System.Text.RegularExpressions;
using FluentValidation;

namespace FarmMonitoring.Application.Features.DeviceMedia;

public sealed record DeviceMediaPolicy(int MissionId,int GatewayId,int ServiceId,int PlanRevision,bool RecordVideo,
    DateTimeOffset ValidFrom,DateTimeOffset ValidUntil,long MaxBytes,int MaxDurationSeconds);
public sealed record DeviceMediaManifest(string ClientMediaId,int ServiceId,int PlanRevision,string ContentType,
    DateTimeOffset StartedAt,DateTimeOffset EndedAt,double DurationSeconds,int Width,int Height,string Codec,long TotalBytes,string Sha256);
public sealed record DeviceMediaView(int Id,int MissionId,string ClientMediaId,string Sha256,long TotalBytes,long UploadedBytes,string UploadStatus);
public sealed record DeviceMediaCompletion(long TotalBytes,string Sha256);
public interface IDeviceMediaRepository
{
    Task<DeviceMediaPolicy> Policy(int gateway,int mission,CancellationToken ct);
    Task<DeviceMediaView> Create(int gateway,int mission,DeviceMediaManifest manifest,CancellationToken ct);
    Task<DeviceMediaView> Get(int gateway,int mission,int id,CancellationToken ct);
    Task<DeviceMediaView> Append(int gateway,int mission,int id,long offset,string hash,byte[] bytes,CancellationToken ct);
    Task<DeviceMediaView> Complete(int gateway,int mission,int id,DeviceMediaCompletion request,CancellationToken ct);
}
public sealed class DeviceMediaService(IDeviceMediaRepository repository)
{
    public const int ChunkBytes=1024*1024;
    public static bool Hash(string? value) => value is not null && Regex.IsMatch(value,"^[a-f0-9]{64}$");
    public static void Validate(DeviceMediaManifest m)
    {
        if (m.ClientMediaId is null || !Regex.IsMatch(m.ClientMediaId,"^[A-Za-z0-9_-]{1,160}$") || m.ServiceId<=0 || m.PlanRevision<0 ||
            m.ContentType!="video/mp4" || m.Codec!="h264" || m.Width is <1 or >1920 || m.Height is <1 or >1080 ||
            !double.IsFinite(m.DurationSeconds) || m.DurationSeconds is <=0 or >300 || m.TotalBytes is <=0 or >104857600 || !Hash(m.Sha256) ||
            m.StartedAt>=m.EndedAt || (m.EndedAt-m.StartedAt).TotalSeconds>310)
            throw new ValidationException("Thông tin mô tả tệp MP4 H.264 hoặc giới hạn tệp không hợp lệ.");
    }
    public Task<DeviceMediaPolicy> Policy(int g,int m,CancellationToken ct)=>repository.Policy(g,m,ct);
    public Task<DeviceMediaView> Create(int g,int m,DeviceMediaManifest value,CancellationToken ct) { Validate(value); return repository.Create(g,m,value,ct); }
    public Task<DeviceMediaView> Get(int g,int m,int id,CancellationToken ct)=>repository.Get(g,m,id,ct);
    public Task<DeviceMediaView> Append(int g,int m,int id,long offset,string hash,byte[] bytes,CancellationToken ct)
    {
        if (offset<0 || !Hash(hash) || bytes.Length is <1 or >ChunkBytes || Convert.ToHexStringLower(SHA256.HashData(bytes))!=hash)
            throw new ValidationException("Kích thước, vị trí hoặc mã kiểm tra của phần dữ liệu không hợp lệ.");
        return repository.Append(g,m,id,offset,hash,bytes,ct);
    }
    public Task<DeviceMediaView> Complete(int g,int m,int id,DeviceMediaCompletion value,CancellationToken ct)
    {
        if (value.TotalBytes<=0 || !Hash(value.Sha256)) throw new ValidationException("Mã kiểm tra khi hoàn tất tải lên không hợp lệ.");
        return repository.Complete(g,m,id,value,ct);
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.DeviceMedia;
using FarmMonitoring.Application.Features.UavServices;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using FluentValidation;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class DeviceMediaRepository(AppDbContext db,IUavVideoStorage storage,UavVideoSettings settings,TimeProvider clock,IRentalEntitlementService entitlements) : IDeviceMediaRepository
{
    private async Task<(Mission Mission,UavServiceRequest Service)> Scope(int gateway,int mission,CancellationToken ct)
    {
        if (!await db.Gateways.AnyAsync(x=>x.Id==gateway && x.IsActive && x.GatewayType==GatewayTypes.Uav,ct))
            throw new AccessDeniedException("Cần một bộ thu UAV đang hoạt động.");
        var m=await db.Missions.SingleOrDefaultAsync(x=>x.Id==mission,ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
        if(m.GatewayId!=gateway) throw AccessDeniedException.OutsideScope();
        var s=await db.Set<UavServiceRequest>().SingleOrDefaultAsync(x=>x.MissionId==mission,ct) ?? throw new NotFoundException("Chưa liên kết dịch vụ video.");
        if(s.Type!="BOTH" || s.GatewayId!=gateway || s.UavId!=m.UavId || s.FarmId!=m.FarmId || s.ZoneId!=m.ZoneId ||
            s.StartAt is null || s.EndAt is null || m.ScheduledStartAt!=s.StartAt || m.ScheduledEndAt!=s.EndAt ||
            m.Status is not (MissionStatus.SCHEDULED or MissionStatus.RUNNING or MissionStatus.COMPLETED))
            throw new AccessDeniedException("Nhiệm vụ không khớp với dịch vụ video đã lên lịch.");
        return(m,s);
    }
    private async Task<T> Locked<T>(int g,int m,Func<Mission,UavServiceRequest,Task<T>> action,CancellationToken ct)
    {
        await using var transaction=await db.Database.BeginTransactionAsync(ct);
        // Use the existing scheduling/service lock order, including manual upload and acceptance.
        await FlightReservation.LockAsync(db,ct);
        await db.Missions.FromSqlInterpolated($"SELECT * FROM missions WHERE id={m} FOR UPDATE").LoadAsync(ct);
        await db.Set<UavServiceRequest>().FromSqlInterpolated($"SELECT * FROM uav_service_requests WHERE mission_id={m} FOR UPDATE").LoadAsync(ct);
        var scope=await Scope(g,m,ct);
        var result=await action(scope.Mission,scope.Service);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return result;
    }
    private static DeviceMediaView View(DeviceMediaUpload x)=>new(x.Id,x.MissionId,x.ClientMediaId,x.Sha256,x.TotalBytes,x.UploadedBytes,x.VideoId is null?"UPLOADING":"UPLOADED");
    private static void Mutable(UavServiceRequest s)
    {
        if(s.AcceptanceStatus=="ACCEPTED" || s.UploadStatus=="UPLOADING") throw new ConflictException("Kết quả đã được chấp nhận hoặc người dùng đang tải video lên.");
    }
    private async Task AuthorizeCapture(int gateway,Mission mission,UavServiceRequest service,DeviceMediaManifest manifest,CancellationToken ct)
    {
        // Check the historical capture interval, not upload time: a valid clip may arrive after expiry.
        foreach(var resource in new[]{(RentalEntitlementResource.UavGateway,gateway),(RentalEntitlementResource.Uav,mission.UavId??0)})
        {
            var right=await entitlements.AuthorizeAsync(new(service.FarmId,service.RequestedById,resource.Item1,resource.Item2,null,manifest.StartedAt),ct);
            if(!right.Allowed || right.EffectiveUntil is not DateTimeOffset until || manifest.EndedAt>until)
                throw new AccessDeniedException("Bản ghi nằm ngoài thời hạn thuê hoặc phạm vi tài nguyên được phép.");
        }
    }
    private async Task<DeviceMediaUpload> Session(int g,Mission m,UavServiceRequest s,int id,CancellationToken ct)
    {
        var row=await db.Set<DeviceMediaUpload>().SingleOrDefaultAsync(x=>x.Id==id && x.GatewayId==g && x.MissionId==m.Id,ct)
            ?? throw new NotFoundException("Không tìm thấy phiên tải lên.");
        if(row.ServiceId!=s.Id || row.PlanRevision!=m.PlanRevision) throw new ConflictException("Phiên bản kế hoạch dữ liệu đã thay đổi.");
        return row;
    }
    public Task<DeviceMediaPolicy> Policy(int g,int m,CancellationToken ct)=>Locked(g,m,async(mission,s)=>
    {
        var now=clock.GetUtcNow();
        var allowed=mission.Status is MissionStatus.SCHEDULED or MissionStatus.RUNNING && s.AcceptanceStatus!="ACCEPTED" && now>=s.StartAt && now<s.EndAt;
        var gatewayRight=await entitlements.AuthorizeAsync(new(s.FarmId,s.RequestedById,RentalEntitlementResource.UavGateway,g,null,now),ct);
        var uavRight=mission.UavId is int uav ? await entitlements.AuthorizeAsync(new(s.FarmId,s.RequestedById,RentalEntitlementResource.Uav,uav,null,now),ct):null;
        var until=s.EndAt!.Value;
        if(gatewayRight.Allowed && gatewayRight.EffectiveUntil is DateTimeOffset gatewayEnd && gatewayEnd<until) until=gatewayEnd;
        if(uavRight is { Allowed:true,EffectiveUntil:DateTimeOffset uavEnd } && uavEnd<until) until=uavEnd;
        return new DeviceMediaPolicy(m,g,s.Id,mission.PlanRevision,allowed && gatewayRight.Allowed && uavRight is {Allowed:true},s.StartAt!.Value,until,settings.MaxBytes,300);
    },ct);
    public Task<DeviceMediaView> Create(int g,int m,DeviceMediaManifest manifest,CancellationToken ct)=>Locked(g,m,async(mission,s)=>
    {
        var json=JsonSerializer.Serialize(manifest);
        var old=await db.Set<DeviceMediaUpload>().SingleOrDefaultAsync(x=>x.GatewayId==g && x.MissionId==m && x.ClientMediaId==manifest.ClientMediaId,ct);
        if(old is not null)
        {
            if(old.ManifestJson!=json || old.PlanRevision!=mission.PlanRevision) throw new ConflictException("Thông tin mô tả tệp đã chốt bị thay đổi.");
            return View(old);
        }
        Mutable(s);
        await AuthorizeCapture(g,mission,s,manifest,ct);
        if(manifest.ServiceId!=s.Id || manifest.PlanRevision!=mission.PlanRevision || manifest.StartedAt<s.StartAt || manifest.EndedAt>s.EndAt ||
            manifest.EndedAt>clock.GetUtcNow().AddSeconds(5) || manifest.TotalBytes>settings.MaxBytes)
            throw new ConflictException("Bản ghi nằm ngoài phạm vi, phiên bản hoặc giới hạn dịch vụ đã duyệt.");
        if(await db.Set<DeviceMediaUpload>().CountAsync(x=>x.MissionId==m,ct)>=4 ||
            (await db.Set<DeviceMediaUpload>().Where(x=>x.MissionId==m && x.VideoId==null).SumAsync(x=>(long?)x.TotalBytes,ct)??0)+manifest.TotalBytes>settings.MaxBytes)
            throw new ConflictException("Nhiệm vụ đã đạt giới hạn tải lên. Vui lòng đối soát các phiên hiện có.");
        var row=new DeviceMediaUpload{GatewayId=g,MissionId=m,ServiceId=s.Id,PlanRevision=mission.PlanRevision,ClientMediaId=manifest.ClientMediaId,
            ManifestJson=json,Sha256=manifest.Sha256,TotalBytes=manifest.TotalBytes,CreatedAt=clock.GetUtcNow()};
        db.Add(row); await db.SaveChangesAsync(ct); return View(row);
    },ct);
    public Task<DeviceMediaView> Get(int g,int m,int id,CancellationToken ct)=>Locked(g,m,async(mission,s)=>View(await Session(g,mission,s,id,ct)),ct);
    public Task<DeviceMediaView> Append(int g,int m,int id,long offset,string hash,byte[] bytes,CancellationToken ct)=>Locked(g,m,async(mission,s)=>
    {
        var row=await Session(g,mission,s,id,ct);
        if(row.VideoId is not null) return View(row);
        Mutable(s);
        await AuthorizeCapture(g,mission,s,JsonSerializer.Deserialize<DeviceMediaManifest>(row.ManifestJson)!,ct);
        if(offset!=row.UploadedBytes || bytes.LongLength>row.TotalBytes-offset) throw new ConflictException("Vị trí tải lên đã thay đổi. Hãy đọc lại vị trí đã lưu trước khi thử lại.");
        db.Add(new DeviceMediaChunk{UploadId=id,Offset=offset,Content=bytes,Sha256=hash}); row.UploadedBytes+=bytes.Length;
        return View(row);
    },ct);
    public async Task<DeviceMediaView> Complete(int g,int m,int id,DeviceMediaCompletion request,CancellationToken ct)
    {
        StoredUavVideo? stored=null;
        try
        {
            return await Locked(g,m,async(mission,s)=>
            {
                var row=await Session(g,mission,s,id,ct);
                if(request.TotalBytes!=row.TotalBytes || request.Sha256!=row.Sha256) throw new ConflictException("Thông tin mô tả khi hoàn tất đã thay đổi.");
                if(row.VideoId is not null) return View(row);
                Mutable(s);
                await AuthorizeCapture(g,mission,s,JsonSerializer.Deserialize<DeviceMediaManifest>(row.ManifestJson)!,ct);
                if(mission.Status!=MissionStatus.COMPLETED) throw new ConflictException("Hoàn tất chuyến bay trước khi bàn giao kết quả.");
                if(row.UploadedBytes!=row.TotalBytes) throw new ConflictException("Tải lên chưa hoàn tất.");
                var temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".mp4");
                await using var file=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,81920,FileOptions.Asynchronous|FileOptions.DeleteOnClose);
                using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long offset=0;
                await foreach(var chunk in db.Set<DeviceMediaChunk>().AsNoTracking().Where(x=>x.UploadId==id).OrderBy(x=>x.Offset).AsAsyncEnumerable().WithCancellation(ct))
                {
                    if(chunk.Offset!=offset || Convert.ToHexStringLower(SHA256.HashData(chunk.Content))!=chunk.Sha256) throw new ValidationException("Kiểm tra tính toàn vẹn của phần dữ liệu đã lưu không thành công.");
                    digest.AppendData(chunk.Content); await file.WriteAsync(chunk.Content,ct); offset+=chunk.Content.Length;
                }
                if(offset!=row.TotalBytes || Convert.ToHexStringLower(digest.GetHashAndReset())!=row.Sha256) throw new ValidationException("Mã kiểm tra video đã lưu không khớp.");
                file.Position=0; stored=await storage.SaveAsync(file,row.TotalBytes,ct);
                var manifest=JsonSerializer.Deserialize<DeviceMediaManifest>(row.ManifestJson)!;
                if(Math.Abs(stored.DurationSeconds-manifest.DurationSeconds)>2 || stored.DurationSeconds>300)
                { storage.Delete(stored.Key); stored=null; throw new ValidationException("Thời lượng video khác với thông tin mô tả."); }
                var now=clock.GetUtcNow();
                var video=new UavServiceVideo{RequestId=s.Id,Name=$"gateway-{g}-clip-{id}.mp4",StorageKey=stored.Key,Bytes=stored.Bytes,DurationSeconds=stored.DurationSeconds,
                    UploadedByGatewayId=g,UploadedAt=now,RetainUntil=now.AddDays(storage.RetentionDays)};
                db.Add(video); await db.SaveChangesAsync(ct); row.VideoId=video.Id;
                s.UploadStatus="READY"; s.Status="RESULTS_READY"; s.AcceptanceStatus="PENDING"; s.Revision++;
                // Bytes/offset and receipt share one transaction; lost responses never create another video.
                await db.Set<DeviceMediaChunk>().Where(x=>x.UploadId==id).ExecuteDeleteAsync(ct);
                return View(row);
            },ct);
        }
        // Commit may have succeeded even when its response is lost. Keep a private orphan
        // for reconciliation rather than risk deleting a file referenced by a committed receipt.
        catch { throw; }
    }
}

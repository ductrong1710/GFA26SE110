using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.UavServices;

public sealed class UavServiceService(IUavServiceRepository repository, IMissionRepository missions, MissionLifecycle lifecycle,
    IUavVideoStorage videos, ICurrentUser current, TimeProvider clock, IValidator<PageQuery> pages)
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
    private static DateTimeOffset Utc(DateTimeOffset value) => new(value.UtcTicks - value.UtcTicks % 10,TimeSpan.Zero);
    private static void Require(bool condition,string message) { if (!condition) throw new ValidationException([new FluentValidation.Results.ValidationFailure("",message)]); }
    private static string Text(string? value,int limit,bool required = true)
    {
        var text = value?.Trim() ?? "";
        Require((!required || text.Length > 0) && text.Length <= limit,$"Text must contain {(required ? "1" : "0")} to {limit} characters."); return text;
    }
    private static void Revision(UavServiceRequest row,int expected)
    {
        if (expected <= 0 || row.Revision != expected || expected == int.MaxValue) throw new ConflictException("Dịch vụ đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
    }
    private static UavServiceQuote Quote(UavServiceRequest row,int version)
    {
        var quote = row.Quotes.MaxBy(x => x.Version);
        if (quote == null || quote.Version != version) throw new ConflictException("Báo giá đã thay đổi. Vui lòng dùng phiên bản hiện tại."); return quote;
    }
    private void Audit(UavServiceRequest row,string action,string note)
    {
        row.Revision++; row.History.Add(new() { ActorId = Actor,Action = action,Note = note,At = clock.GetUtcNow() });
    }
    private async Task<UavServiceDetail> Change(int id,int revision,UavServiceAccess access,string action,Func<UavServiceRequest,Task> change,CancellationToken ct)
    {
        await repository.WithAsync(Actor,id,access,async row => { Revision(row,revision); await change(row); Audit(row,action,action == "ACCEPTANCE_RECORDED" ? row.AcceptanceReason ?? row.AcceptanceStatus : action == "FLIGHT_RECORDED" ? row.FlightNote! : action); return true; },ct);
        return await GetAsync(id,ct);
    }
    public async Task<PagedResult<UavServiceSummary>> ListAsync(PageQuery query,CancellationToken ct) { await pages.ValidateAndThrowAsync(query,ct); return await repository.ListAsync(Actor,query,ct); }
    public async Task<UavServiceDetail> GetAsync(int id,CancellationToken ct)
    {
        var detail = await repository.GetAsync(Actor,id,clock.GetUtcNow(),ct);
        return detail.MissionId is int mission ? detail with { DataTransfer = await missions.DataTransferAsync(mission,ct) } : detail;
    }
    public Task<UavOperator[]> OperatorsAsync(CancellationToken ct) => repository.OperatorsAsync(Actor,ct);
    public async Task<UavServiceDetail> CreateAsync(UavServiceCreate request,CancellationToken ct)
    {
        Require(request.Type is "SENSOR" or "VIDEO" or "BOTH","Chọn SENSOR, VIDEO hoặc BOTH.");
        Window(request.DesiredStartAt,request.DesiredEndAt);
        var row = new UavServiceRequest { FarmId = request.FarmId,ZoneId = request.ZoneId,RequestedById = Actor,Type = request.Type,
            DesiredStartAt = Utc(request.DesiredStartAt),DesiredEndAt = Utc(request.DesiredEndAt),Notes = Text(request.Notes,2000,false),CreatedAt = clock.GetUtcNow(),UploadStatus = request.Type == "SENSOR" ? "NOT_REQUIRED" : "PENDING" };
        row.History.Add(new() { ActorId = Actor,Action = "SUBMITTED",At = clock.GetUtcNow() });
        return await GetAsync(await repository.CreateAsync(Actor,row,ct),ct);
    }
    private void Window(DateTimeOffset start,DateTimeOffset end) => Require(start > clock.GetUtcNow() && end > start && end - start <= TimeSpan.FromHours(24),"Chọn khung giờ trong tương lai, tối đa 24 giờ.");
    public Task<UavServiceDetail> QuoteAsync(int id,UavQuoteRequest request,CancellationToken ct) => Change(id,request.ExpectedRevision,UavServiceAccess.Admin,"QUOTED",async row =>
    {
        if (row.StartAt != null || row.Quotes.Any(x => x.Payment != null)) throw new ConflictException("Cần đối soát trước khi thay đổi dịch vụ đã lên lịch hoặc đã thanh toán.");
        var scope = Text(request.Scope,2000);
        Require(request.FlightMinutes is > 0 and <= 1440,"Thời gian bay phải từ 1 đến 1.440 phút.");
        Require(request.Lines is { Length: > 0 and <= 30 },"Nhập từ 1 đến 30 dòng báo giá.");
        foreach (var line in request.Lines)
        {
            Require(line != null && line.Kind is "SCOPE" or "FLIGHT" or "TRAVEL" or "EXTRA","Loại khoản mục báo giá không hợp lệ.");
            Text(line!.Description,300); Require(line.AmountVnd is >= 0 and <= 1_000_000_000,"Số tiền của khoản mục không hợp lệ.");
        }
        var total = request.Lines.Sum(x => x.AmountVnd);
        Require(total <= 1_000_000_000,"Tổng báo giá vượt quá 1 tỷ đồng.");
        await repository.ValidateOperatorAsync(request.OperatorId,ct);
        if (request.CoveredContractId is int contract)
        {
            Require(total == 0,"Dịch vụ đi kèm không được phát sinh phí."); Text(request.CoverageReason,1000);
            await repository.ValidateCoverageAsync(contract,row,row.DesiredEndAt,ct);
        }
        else Require(total > 0,"Báo giá 0 đồng phải chỉ rõ hợp đồng bao gồm dịch vụ này.");
        row.CoveredContractId = request.CoveredContractId; row.CoverageReason = Text(request.CoverageReason,1000,false); row.OperatorId = request.OperatorId;
        row.Quotes.Add(new() { Version = (row.Quotes.MaxBy(x => x.Version)?.Version ?? 0) + 1,Scope = scope,FlightMinutes = request.FlightMinutes,
            LinesJson = JsonSerializer.Serialize(request.Lines),TotalVnd = total,CreatedById = Actor,CreatedAt = clock.GetUtcNow() });
        row.Status = "QUOTED";
    },ct);
    public Task<UavServiceDetail> AcceptQuoteAsync(int id,UavQuoteAcceptance request,CancellationToken ct) => Change(id,request.ExpectedRevision,UavServiceAccess.Owner,"QUOTE_ACCEPTED",row =>
    {
        var quote = Quote(row,request.QuoteVersion);
        if (quote.AcceptedAt != null || row.StartAt != null) throw new ConflictException("Báo giá đã được chấp nhận hoặc dịch vụ đã lên lịch.");
        quote.AcceptedAt = clock.GetUtcNow(); quote.AcceptedById = Actor; row.Status = "ACCEPTED"; return Task.CompletedTask;
    },ct);
    public Task<UavServiceDetail> ConfirmPaymentAsync(int id,UavPaymentRequest request,CancellationToken ct) => Change(id,request.ExpectedRevision,UavServiceAccess.Admin,"PAYMENT_CONFIRMED",row =>
    {
        var quote = Quote(row,request.QuoteVersion);
        if (quote.AcceptedAt == null || quote.TotalVnd <= 0 || quote.Payment != null || row.StartAt != null) throw new ConflictException("Chỉ thanh toán được báo giá hiện tại đã được chấp nhận và chưa thanh toán.");
        Require(request.AmountVnd == quote.TotalVnd,"Số tiền nhận được phải khớp với báo giá đã chấp nhận.");
        Require(request.PaidAt >= DateTimeOffset.UnixEpoch && request.PaidAt <= clock.GetUtcNow(),"Thời điểm thanh toán không hợp lệ.");
        var reference = Text(request.Reference,200,false); var evidence = EvidenceImages.Decode(request.Evidence);
        Require(reference.Length > 0 || evidence.Count > 0,"Cần mã tham chiếu hoặc chứng từ thanh toán.");
        quote.Payment = new() { AmountVnd = quote.TotalVnd,PaidAt = request.PaidAt.ToUniversalTime(),Reference = reference,EvidenceJson = JsonSerializer.Serialize(EvidenceImages.Encode(evidence)),VerifiedById = Actor,VerifiedAt = clock.GetUtcNow() };
        row.Status = "PAID"; return Task.CompletedTask;
    },ct);
    public Task<UavServiceDetail> ScheduleAsync(int id,UavScheduleRequest request,CancellationToken ct) => Change(id,request.ExpectedRevision,UavServiceAccess.Admin,"SCHEDULED",async row =>
    {
        var quote = Quote(row,request.QuoteVersion);
        if (row.StartAt != null || quote.AcceptedAt == null || quote.TotalVnd > 0 && quote.Payment == null) throw new ConflictException("Chấp nhận báo giá hiện tại và xác nhận phí trước khi lên lịch.");
        // Match PostgreSQL microseconds before comparing a repeated boundary timestamp.
        var start = Utc(request.StartAt); var end = Utc(request.EndAt);
        Window(start,end);
        Require(request.UavId > 0,"Vui lòng chọn UAV.");
        Require(start >= row.DesiredStartAt && end <= row.DesiredEndAt,"Lịch phải nằm trong khung giờ khách hàng yêu cầu.");
        Require((end - start).TotalMinutes >= quote.FlightMinutes,"Lịch phải đủ thời gian bay theo báo giá.");
        await repository.ValidateOperatorAsync(row.OperatorId!.Value,ct);
        if (row.CoveredContractId is int contract) await repository.ValidateCoverageAsync(contract,row,end,ct);
        Mission mission;
        if (row.Type == "VIDEO")
        {
            Require(request.MissionId == null,"Dịch vụ chỉ quay video không tạo nhiệm vụ cảm biến.");
            mission = new() { FarmId = row.FarmId,ZoneId = row.ZoneId,CreatedByUserId = row.RequestedById };
        }
        else
        {
            Require(request.MissionId > 0,"Chọn nhiệm vụ cảm biến của chủ nông trại.");
            mission = await missions.FindAsync(request.MissionId!.Value,true,ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
            if (mission.FarmId != row.FarmId || mission.ZoneId != row.ZoneId || mission.CreatedByUserId != row.RequestedById || mission.Status != MissionStatus.PENDING) throw new BusinessRuleException("Chọn nhiệm vụ đang chờ của chủ nông trại này trong cùng nông trại và khu vực.");
            await missions.EnsureNoServicePlanChangeAsync(mission.Id,ct);
        }
        mission.UavId = request.UavId; mission.GatewayId = request.GatewayId; mission.ScheduledStartAt = start; mission.ScheduledEndAt = end;
        if (row.Type == "VIDEO") { await lifecycle.ValidateResources(mission,false,ct); await lifecycle.CheckOverlap(mission,false,ct); }
        else { MissionLaunchRules.Invalidate(mission); await lifecycle.ChangeStatusAsync(mission,MissionStatus.SCHEDULED,new(null,null,"Đã lên lịch cho dịch vụ UAV.",null),Actor,null,ct); }
        if (mission.Gateway?.UavId is int assignedUav && assignedUav != mission.UavId) throw new BusinessRuleException("Bộ thu đang được gán cho UAV khác.");
        row.MissionId = request.MissionId; row.UavId = request.UavId; row.GatewayId = request.GatewayId; row.StartAt = mission.ScheduledStartAt; row.EndAt = mission.ScheduledEndAt;
        row.ScheduledById = Actor; row.Status = "SCHEDULED"; row.FlightStatus = "SCHEDULED";
    },ct);
    public Task<UavServiceDetail> FlightAsync(int id,UavFlightRequest request,CancellationToken ct) => Change(id,request.ExpectedRevision,UavServiceAccess.Operator,"FLIGHT_RECORDED",async row =>
    {
        if (row.Type != "VIDEO") throw new ConflictException("Nhiệm vụ cảm biến liên kết sử dụng bộ thu hiện tại và quy trình xác nhận khởi hành.");
        var valid = row.FlightStatus == "SCHEDULED" && request.Status is "RUNNING" or "FAILED" || row.FlightStatus == "RUNNING" && request.Status is "COMPLETED" or "FAILED";
        if (!valid) throw new ConflictException("Không thể chuyển chuyến bay sang trạng thái này.");
        if (request.Status == "RUNNING" && (clock.GetUtcNow() < row.StartAt || clock.GetUtcNow() >= row.EndAt)) throw new ConflictException("Ghi nhận khởi hành trong khung giờ đã lên lịch.");
        if (request.Status == "RUNNING")
        {
            var mission = new Mission { FarmId = row.FarmId,ZoneId = row.ZoneId,CreatedByUserId = row.RequestedById,UavId = row.UavId,GatewayId = row.GatewayId,ScheduledStartAt = row.StartAt,ScheduledEndAt = row.EndAt };
            await lifecycle.ValidateResources(mission,false,ct);
            if ((await missions.ReservationConflictsAsync(mission,true,null,ct,row.Id)).Count > 0) throw new ConflictException("Thiết bị vẫn đang được giữ cho công việc khác. Vui lòng liên hệ quản trị viên.");
        }
        row.FlightNote = Text(request.Note,2000); row.FlightStatus = request.Status; row.Status = request.Status == "COMPLETED" ? "RESULTS_PENDING" : request.Status;
    },ct);
    private async Task Completed(UavServiceRequest row,CancellationToken ct)
    {
        var status = row.MissionId is int id ? (await missions.FindAsync(id,false,ct))?.Status.ToString() : row.FlightStatus;
        if (status != "COMPLETED") throw new ConflictException("Hoàn tất chuyến bay trước khi bàn giao kết quả.");
    }
    public Task<UavServiceDetail> AcceptAsync(int id,UavAcceptanceRequest request,CancellationToken ct) => Change(id,request.ExpectedRevision,UavServiceAccess.Owner,"ACCEPTANCE_RECORDED",async row =>
    {
        Require(request.Decision is "ACCEPTED" or "REJECTED","Chọn chấp nhận (ACCEPTED) hoặc từ chối (REJECTED).");
        if (row.AcceptanceStatus == "ACCEPTED") throw new ConflictException("Kết quả đã được chấp nhận.");
        if (row.UploadStatus == "UPLOADING") throw new ConflictException("Chờ tải video xong trước khi chấp nhận kết quả.");
        await Completed(row,ct);
        if (row.Type != "SENSOR" && !row.Videos.Any(x => x.RetainUntil > clock.GetUtcNow())) throw new ConflictException("Cần tải lên một video có thể phát được.");
        row.AcceptanceReason = Text(request.Reason,2000,request.Decision == "REJECTED"); row.AcceptanceStatus = request.Decision; row.Status = request.Decision == "ACCEPTED" ? "CLOSED" : "REWORK";
    },ct);
    public async Task<UavServiceDetail> UploadAsync(int id,int revision,string name,Stream stream,long bytes,CancellationToken ct)
    {
        name = Text(Path.GetFileName(name),200);
        Require(Path.GetExtension(name).Equals(".mp4",StringComparison.OrdinalIgnoreCase),"Vui lòng tải lên tệp MP4.");
        await repository.WithAsync(Actor,id,UavServiceAccess.Operator,async row =>
        {
            Revision(row,revision); await Completed(row,ct);
            // A crashed verifier must not leave the operator permanently unable to retry.
            var activeUpload = row.UploadStatus == "UPLOADING" && row.History.Any(x => x.Action == "UPLOAD_STARTED" && x.At > clock.GetUtcNow().AddMinutes(-15));
            if (row.Type == "SENSOR" || row.AcceptanceStatus == "ACCEPTED" || activeUpload) throw new ConflictException("Không thể bắt đầu tải lên hoặc đang có lượt tải. Vui lòng tải lại trang trước khi thử lại.");
            row.UploadStatus = "UPLOADING"; Audit(row,"UPLOAD_STARTED",name); return true;
        },ct);
        StoredUavVideo? stored = null;
        try
        {
            stored = await videos.SaveAsync(stream,bytes,ct);
            await repository.WithAsync(Actor,id,UavServiceAccess.Operator,row =>
            {
                Revision(row,revision + 1);
                row.Videos.Add(new() { StorageKey = stored.Key,Name = name,Bytes = stored.Bytes,DurationSeconds = stored.DurationSeconds,UploadedById = Actor,UploadedAt = clock.GetUtcNow(),RetainUntil = clock.GetUtcNow().AddDays(videos.RetentionDays) });
                row.UploadStatus = "READY"; row.AcceptanceStatus = "PENDING"; row.Status = "RESULTS_READY"; Audit(row,"VIDEO_UPLOADED",name); return Task.FromResult(true);
            },ct);
        }
        catch
        {
            if (stored != null) videos.Delete(stored.Key);
            await repository.WithAsync(Actor,id,UavServiceAccess.Operator,row => { if (row.Revision == revision + 1 && row.UploadStatus == "UPLOADING") { row.UploadStatus = "FAILED"; Audit(row,"UPLOAD_FAILED",name); } return Task.FromResult(true); },CancellationToken.None);
            throw;
        }
        return await GetAsync(id,ct);
    }
    public async Task<Stream> OpenVideoAsync(int actor,int id,int videoId,CancellationToken ct)
    {
        var key = await repository.WithAsync(actor,id,UavServiceAccess.Read,row =>
        {
            var video = row.Videos.SingleOrDefault(x => x.Id == videoId) ?? throw new NotFoundException("Không tìm thấy video.");
            if (video.RetainUntil <= clock.GetUtcNow()) throw new NotFoundException("Đã hết thời hạn lưu video."); return Task.FromResult(video.StorageKey);
        },ct);
        return videos.Open(key);
    }
}

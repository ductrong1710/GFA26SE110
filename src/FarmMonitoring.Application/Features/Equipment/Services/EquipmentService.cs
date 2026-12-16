using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Equipment;

public sealed class EquipmentService(IEquipmentRepository repository, TimeProvider clock, IValidator<PageQuery> pages,
    IValidator<UavRequest> uavs, IValidator<GatewayRequest> gateways, IValidator<EquipmentStatusRequest> statuses,
    IValidator<AssignUavRequest> assignments, IValidator<GatewayQuery> gatewayQueries, ICurrentUser current)
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
    public async Task<PagedResult<UavResponse>> ListUavsAsync(PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.ListUavsAsync(query, Actor, clock.GetUtcNow(), ct);
    }
    public async Task<PagedResult<GatewayResponse>> ListGatewaysAsync(GatewayQuery query, CancellationToken ct)
    {
        await gatewayQueries.ValidateAndThrowAsync(query, ct);
        var result = await repository.ListGatewaysAsync(query, Actor, clock.GetUtcNow(), ct);
        var now = clock.GetUtcNow();
        return result with { Items = result.Items.Select(x => x with {
            Status = GatewayPresence.Status(x.IsActive, x.LastSeenAt, now) }).ToArray() };
    }
    public async Task<GatewayHeartbeatResponse> HeartbeatAsync(int gatewayId, int authenticatedGateway, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Danh tính bộ thu không khớp với đường dẫn.");
        var now = clock.GetUtcNow();
        if (!await repository.RecordHeartbeatAsync(gatewayId, now, ct))
            throw new AccessDeniedException("Bộ thu đã ngừng hoạt động hoặc không khả dụng.");
        return new(gatewayId, "ONLINE", now);
    }
    public async Task<UavResponse> GetUavAsync(int id, CancellationToken ct)
    {
        var row = await RequireUavAsync(id, ct);
        return ToResponse(row) with { Rental = await repository.ReadRentalAsync(id, true, Actor, clock.GetUtcNow(), ct) };
    }
    public async Task<GatewayResponse> GetGatewayAsync(int id, CancellationToken ct)
    {
        var row = await RequireGatewayAsync(id, ct);
        return ToResponse(row) with { Rental = await repository.ReadRentalAsync(id, false, Actor, clock.GetUtcNow(), ct) };
    }
    public async Task<PagedResult<RegistrationCandidate>> RegistrationCandidatesAsync(string deploymentRole, PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        if (deploymentRole != "UAV" && !GatewayTypes.IsSupported(deploymentRole))
            throw new ValidationException("Chọn thiết bị bay, bộ thu trên thiết bị bay hoặc bộ thu dữ liệu cảm biến.");
        return await repository.RegistrationCandidatesAsync(deploymentRole, query, ct);
    }

    public async Task<UavResponse> CreateUavAsync(UavRequest request, CancellationToken ct)
    {
        await uavs.ValidateAndThrowAsync(request, ct);
        var uav = new Uav { CreatedAt = clock.GetUtcNow() };
        Apply(uav, request);
        var id = await repository.RegisterAsync(new AssetHistory
        {
            Uav = uav, ActorId = Actor, Action = "REGISTERED", Note = "Đã đăng ký thiết bị.", CreatedAt = uav.CreatedAt
        }, request.InventoryDeviceId, ct);
        return ToResponse(uav.Id == id ? uav : await RequireUavAsync(id, ct));
    }
    public async Task<UavResponse> UpdateUavAsync(int id, UavRequest request, CancellationToken ct)
    {
        await uavs.ValidateAndThrowAsync(request, ct);
        var uav = await RequireUavAsync(id, ct);
        History(uav, "UPDATED", "Đã cập nhật thông tin thiết bị.");
        Apply(uav, request);
        uav.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(ct);
        return ToResponse(uav);
    }
    public async Task<UavResponse> SetUavStatusAsync(int id, EquipmentStatusRequest request, CancellationToken ct)
    {
        await statuses.ValidateAndThrowAsync(request, ct);
        var uav = await RequireUavAsync(id, ct);
        if (uav.IsActive != request.IsActive || uav.Status != request.Status.Trim())
            History(uav, uav.IsActive != request.IsActive ? (request.IsActive == true ? "REACTIVATED" : "RETIRED") : "STATUS_CHANGED",
                $"Trạng thái: {uav.Status} → {request.Status.Trim()}. Hoạt động: {request.IsActive}.");
        uav.Status = request.Status.Trim();
        uav.IsActive = request.IsActive!.Value;
        uav.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(ct);
        return ToResponse(uav);
    }
    public async Task<GatewayResponse> CreateGatewayAsync(GatewayRequest request, CancellationToken ct)
    {
        await gateways.ValidateAndThrowAsync(request, ct);
        var gateway = new Gateway { CreatedAt = clock.GetUtcNow() };
        Apply(gateway, request);
        var id = await repository.RegisterAsync(new AssetHistory
        {
            Gateway = gateway, ActorId = Actor, Action = "REGISTERED", Note = $"Đã đăng ký thiết bị. UAV được gán: {gateway.UavId?.ToString() ?? "chưa gán"}.", CreatedAt = gateway.CreatedAt
        }, request.InventoryDeviceId, ct);
        return ToResponse(gateway.Id == id ? gateway : await RequireGatewayAsync(id, ct));
    }
    public async Task<GatewayResponse> UpdateGatewayAsync(int id, GatewayRequest request, CancellationToken ct)
    {
        await gateways.ValidateAndThrowAsync(request, ct);
        var gateway = await RequireGatewayAsync(id, ct);
        if (gateway.GatewayType != request.GatewayType)
            History(gateway, "TYPE_CHANGED", $"Loại bộ thu: {gateway.GatewayType} → {request.GatewayType}.");
        History(gateway, gateway.UavId != request.UavId ? "TRANSFERRED" : "UPDATED",
            $"UAV được gán: {gateway.UavId?.ToString() ?? "chưa gán"} → {request.UavId?.ToString() ?? "chưa gán"}.");
        Apply(gateway, request);
        gateway.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(ct);
        return ToResponse(gateway);
    }
    public async Task<GatewayResponse> SetGatewayStatusAsync(int id, EquipmentStatusRequest request, CancellationToken ct)
    {
        await statuses.ValidateAndThrowAsync(request, ct);
        var gateway = await RequireGatewayAsync(id, ct);
        if (gateway.IsActive != request.IsActive || gateway.Status != request.Status.Trim())
            History(gateway, gateway.IsActive != request.IsActive ? (request.IsActive == true ? "REACTIVATED" : "RETIRED") : "STATUS_CHANGED",
                $"Trạng thái: {gateway.Status} → {request.Status.Trim()}. Hoạt động: {request.IsActive}.");
        gateway.Status = request.Status.Trim();
        gateway.IsActive = request.IsActive!.Value;
        gateway.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(ct);
        return ToResponse(gateway);
    }
    public async Task<GatewayResponse> AssignUavAsync(int id, AssignUavRequest request, CancellationToken ct)
    {
        await assignments.ValidateAndThrowAsync(request, ct);
        var gateway = await RequireGatewayAsync(id, ct);
        if (gateway.GatewayType != GatewayTypes.Uav)
            throw new ConflictException("Chỉ bộ thu UAV mới được dùng chức năng gán UAV.");
        if (ApplyUavAssignment(gateway, request.UavId, Actor, clock.GetUtcNow()) is { } history)
            repository.AddHistory(history);
        await repository.SaveAsync(ct);
        return ToResponse(gateway);
    }

    public static AssetHistory? ApplyUavAssignment(Gateway gateway, int? uavId, int actor, DateTimeOffset now)
    {
        var previous = gateway.UavId;
        gateway.UavId = uavId;
        gateway.UpdatedAt = now;
        return previous == uavId ? null : new AssetHistory
        {
            Gateway = gateway, ActorId = actor, CreatedAt = now,
            Action = uavId is null ? "UNASSIGNED" : previous is null ? "ASSIGNED" : "TRANSFERRED",
            Note = $"UAV được gán: {previous?.ToString() ?? "chưa gán"} → {uavId?.ToString() ?? "chưa gán"}."
        };
    }
    public async Task<IReadOnlyList<AssetHistoryResponse>> HistoryAsync(int id, bool uav, CancellationToken ct)
    {
        if (uav) await RequireUavAsync(id, ct); else await RequireGatewayAsync(id, ct);
        return await repository.ReadHistoryAsync(id, uav ? "uav" : "gateway", ct);
    }
    private void History(Uav device, string action, string note) => repository.AddHistory(new AssetHistory
        { Uav = device, ActorId = Actor, Action = action, Note = note, CreatedAt = clock.GetUtcNow() });
    private void History(Gateway device, string action, string note) => repository.AddHistory(new AssetHistory
        { Gateway = device, ActorId = Actor, Action = action, Note = note, CreatedAt = clock.GetUtcNow() });
    private async Task<Uav> RequireUavAsync(int id, CancellationToken ct) =>
        await repository.FindUavAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy UAV.");
    private async Task<Gateway> RequireGatewayAsync(int id, CancellationToken ct) =>
        await repository.FindGatewayAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy bộ thu.");
    private static void Apply(Uav uav, UavRequest request)
    {
        uav.SerialNumber = request.SerialNumber?.Trim();
        uav.Manufacturer = request.Manufacturer?.Trim();
        uav.CommissionedAt = request.CommissionedAt?.ToUniversalTime();
        uav.WarrantyUntil = request.WarrantyUntil?.ToUniversalTime();
        uav.WarrantyNotes = request.WarrantyNotes?.Trim();
        uav.Code = request.Code.Trim(); uav.Name = request.Name.Trim(); uav.Model = request.Model;
        uav.Status = request.Status.Trim(); uav.BatteryPercent = request.BatteryPercent;
        uav.LastSeenAt = request.LastSeenAt?.ToUniversalTime();
    }
    private static void Apply(Gateway gateway, GatewayRequest request)
    {
        gateway.SerialNumber = request.SerialNumber?.Trim();
        gateway.Manufacturer = request.Manufacturer?.Trim();
        gateway.CommissionedAt = request.CommissionedAt?.ToUniversalTime();
        gateway.WarrantyUntil = request.WarrantyUntil?.ToUniversalTime();
        gateway.WarrantyNotes = request.WarrantyNotes?.Trim();
        gateway.Code = request.Code.Trim(); gateway.Name = request.Name.Trim(); gateway.GatewayType = request.GatewayType;
        gateway.Status = request.Status.Trim(); gateway.UavId = request.UavId; gateway.BatteryPercent = request.BatteryPercent;
        gateway.FirmwareVersion = request.FirmwareVersion;
        if (request.HardwareType is not null) gateway.HardwareType = request.HardwareType;
        if (request.HardwareModel is not null)
            gateway.HardwareModel = string.IsNullOrWhiteSpace(request.HardwareModel) ? null : request.HardwareModel.Trim();
    }
    private static UavResponse ToResponse(Uav x) => new(x.Id, x.Code, x.Name, x.Model, x.Status, x.BatteryPercent, x.LastSeenAt, x.IsActive, x.CreatedAt, x.UpdatedAt, null, x.SerialNumber, x.Manufacturer, x.CommissionedAt, x.WarrantyUntil, x.WarrantyNotes);
    private GatewayResponse ToResponse(Gateway x) => new(x.Id, x.Code, x.Name, x.GatewayType,
        GatewayPresence.Status(x.IsActive, x.LastSeenAt, clock.GetUtcNow()), x.UavId, x.BatteryPercent, x.LastSeenAt,
        x.FirmwareVersion, x.IsActive, x.CreatedAt, x.UpdatedAt, null, x.SerialNumber, x.Manufacturer, x.CommissionedAt, x.WarrantyUntil, x.WarrantyNotes,
        x.HardwareType, x.HardwareModel, x.LegacyGatewayType);
}

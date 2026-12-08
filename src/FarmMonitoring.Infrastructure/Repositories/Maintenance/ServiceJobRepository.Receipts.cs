using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ServiceJobRepository
{
    public async Task ReceiveAsync(int id, int number, int deviceId, int actor, ServiceVisitReceipt receipt, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await StaffJobAsync(id, actor, true, ct);
        var item = await db.Set<ServiceVisitItem>().FindAsync([id, number, deviceId], ct)
            ?? throw new NotFoundException("Không có serial này trong bảng kê đã về HQ.");
        var evidence = receipt.Evidence.Trim();
        var status = receipt.Condition == "good" ? InventoryDeviceStatus.Available : InventoryDeviceStatus.Damaged;
        if (item.ReceiptMovementId is int previousId)
        {
            var previous = await db.Set<StockMovement>().SingleAsync(x => x.Id == previousId, ct);
            if (previous.ActorId == actor && previous.Status == status && item.ReceiptEvidence == evidence) return;
            throw new ConflictException("Serial đã có chứng từ thực nhận. Vui lòng tải lại.");
        }
        if (job.Revision != receipt.ExpectedRevision) throw new ConflictException("Công việc đã thay đổi. Vui lòng tải lại bảng kê.");
        if (item.Disposition == "installed" || (item.Disposition == "damaged" || item.IssueMovementId == null) && receipt.Condition == "good")
            throw new BusinessRuleException("Chỉ spare chưa lắp và đã kiểm tốt mới được hoàn khả dụng.");
        var product = await db.Set<InventoryDevice>().Where(d => d.Id == deviceId).Select(d => d.ProductId).SingleAsync(ct);
        await RentalStock.LockTypesAsync(db, [product], ct);
        var device = await db.Set<InventoryDevice>().SingleAsync(d => d.Id == deviceId, ct);
        if (device.Status != InventoryDeviceStatus.Issued ||
            await db.Set<InstallationDeviceSetup>().AnyAsync(s => s.StockSerial.InventoryDeviceId == deviceId && s.ReleasedAt == null, ct))
            throw new ConflictException("Serial đã đổi trạng thái hoặc đang lắp tại Farm. Vui lòng đối soát.");
        var now = clock.GetUtcNow();
        int? claimId;
        if (item.IssueMovementId is int issueId)
        {
            claimId = await db.Set<StockMovement>().Where(m => m.Id == issueId && m.Device.Id == deviceId && m.Status == InventoryDeviceStatus.Issued)
                .Select(m => m.ServiceMaterialSerialId).SingleAsync(ct);
            if (claimId == null || await db.Set<InstallationStockSerial>().AnyAsync(s => s.InventoryDeviceId == deviceId && s.ReleasedAt == null, ct))
                throw new ConflictException("Serial còn ràng buộc với một lượt cấp khác.");
        }
        else
        {
            var old = await db.DeviceIncidents.Where(i => i.Id == job.IncidentId && i.InstallationSetup!.ReleasedAt != null &&
                    i.InstallationSetup.StockSerial.InventoryDeviceId == deviceId)
                .Select(i => i.InstallationSetup!.StockSerial).SingleOrDefaultAsync(ct);
            if (old == null || old.ReleasedAt != null)
                throw new ConflictException("Không xác minh được serial đã tháo trên công việc.");
            old.ReleasedAt = now;
            claimId = old.ServiceMaterialSerialId;
        }
        if (claimId.HasValue)
        {
            var claim = await db.Set<ServiceMaterialSerial>().SingleAsync(s => s.Id == claimId && s.InventoryDeviceId == deviceId, ct);
            if (claim.ReleasedAt != null) throw new ConflictException("Serial đã được thu trước đó.");
            claim.ReleasedAt = now;
        }
        var movement = new StockMovement { Device = device, ServiceMaterialSerialId = claimId, ActorId = actor,
            PreviousStatus = device.Status, Status = status, CreatedAt = now, Reason = $"Thực nhận lượt {number}, công việc #{id}. {evidence}" };
        db.Add(movement);
        device.Status = status;
        await db.SaveChangesAsync(ct);
        item.ReceiptMovementId = movement.Id;
        item.ReceiptEvidence = evidence;
        job.Revision++;
        await db.SaveChangesAsync(ct);
        if (status == InventoryDeviceStatus.Available)
            await RentalStock.GrantInstallationSupplementsAsync(db, [product], now, ct);
        await transaction.CommitAsync(ct);
    }
}

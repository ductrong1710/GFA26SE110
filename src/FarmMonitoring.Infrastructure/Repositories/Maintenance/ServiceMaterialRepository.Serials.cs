using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ServiceMaterialRepository
{
    public async Task<ServiceMaterialDetail> SelectSerialsAsync(int jobId, int id, int actor, SelectMaterialSerials request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await ServiceJobStaffAccess.GetAsync(db, actor, jobId, true, ct, ServiceJobStaffRole.AssignedTechnician);
        var (header, current) = await CurrentAsync(jobId, id, ct);
        var version = request.ExpectedVersion;
        if (version == current && header.Status is ServiceMaterialStatus.IssuePending or ServiceMaterialStatus.IssueReturned or ServiceMaterialStatus.Issued)
        {
            var saved = await SelectedAsync(id, current, ct);
            if (saved.Any(s => s.Claim.SelectedById != actor) ||
                !request.Serials.ToHashSet().SetEquals(saved.Select(s => new MaterialSerialInput(s.Claim.ProductId, s.Code))))
                throw new ConflictException("Danh sách serial của phiên bản này đã được ghi. Vui lòng tải lại phiếu.");
        }
        else
        {
            var correcting = header.Status == ServiceMaterialStatus.IssueReturned;
            if ((!correcting && header.Status != ServiceMaterialStatus.QuantityApproved) || version != (correcting ? current + 1 : current))
                throw new ConflictException("Chỉ khai serial theo lượng đã duyệt và đúng phiên bản của phiếu.");
            await RequirePickupAsync(job, ct);
            var quantities = await QuantitiesAsync(id, current, ct);
            var devices = await ValidateSerialsAsync(quantities, request.Serials, null, ct);
            if (correcting)
            {
                var reason = await db.Set<ServiceMaterialVersion>().Where(v => v.RequestId == id && v.Version == current)
                    .Select(v => v.Reason).SingleAsync(ct);
                db.Add(new ServiceMaterialVersion { RequestId = id, Version = version, SubmittedById = actor, Reason = reason });
                db.AddRange(quantities.Select(q => new ServiceMaterialLine
                    { RequestId = id, Version = version, ProductId = q.Key, Quantity = q.Value }));
            }
            db.AddRange(devices.Values.Select(d => new ServiceMaterialSerial { RequestId = id, Version = version,
                ProductId = d.ProductId, InventoryDeviceId = d.Id, SelectedById = actor }));
            header.Status = ServiceMaterialStatus.IssuePending;
            header.Revision++;
            await db.SaveChangesAsync(ct);
        }
        var detail = await DetailAsync(jobId, id, ct);
        await transaction.CommitAsync(ct);
        return detail;
    }

    public async Task<ServiceMaterialDetail> ReviewIssueAsync(int jobId, int id, int actor, ReviewMaterialQuantity review, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await ServiceJobStaffAccess.GetAsync(db, actor, jobId, true, ct, ServiceJobStaffRole.Administrator);
        var version = review.ExpectedVersion;
        var header = await ForVersionAsync(jobId, id, version, ct);
        var reason = review.Reason?.Trim() ?? "";
        var approved = review.Approve!.Value;
        var previous = await db.Set<ServiceMaterialDecision>().FindAsync([id, version, ServiceMaterialReviewStage.Issue], ct);
        if (previous is not null)
        {
            if (previous.ReviewedById != actor || previous.Approved != approved || previous.Note != reason)
                throw new ConflictException("Phiên bản này đã có quyết định xuất kho. Vui lòng tải lại phiếu.");
        }
        else
        {
            RequireActiveJob(job);
            if (header.Status != ServiceMaterialStatus.IssuePending)
                throw new ConflictException("Phiếu không ở bước chờ duyệt xuất serial.");
            var selected = await SelectedAsync(id, version, ct);
            var now = clock.GetUtcNow();
            if (approved)
            {
                await RequirePickupAsync(job, ct);
                if (selected.Any(s => s.Claim.ReleasedAt != null || s.Claim.SelectedById != job.TechnicianId))
                    throw new ConflictException("Serial đã được giải phóng hoặc kỹ thuật viên phụ trách đã thay đổi.");
                var quantities = await QuantitiesAsync(id, version, ct);
                var inputs = selected.Select(s => new MaterialSerialInput(s.Claim.ProductId, s.Code)).ToArray();
                var devices = await ValidateSerialsAsync(quantities, inputs, id, ct);
                foreach (var (claim, code) in selected)
                {
                    var device = devices[code];
                    db.Add(new StockMovement { Device = device, ServiceMaterialSerialId = claim.Id, ActorId = actor,
                        PreviousStatus = device.Status, Status = InventoryDeviceStatus.Issued, CreatedAt = now,
                        Reason = $"Xuất kho theo phiếu vật tư #{id} cho công việc dịch vụ #{jobId}." });
                    device.Status = InventoryDeviceStatus.Issued;
                }
            }
            else
            {
                foreach (var selection in selected)
                    selection.Claim.ReleasedAt ??= now;
            }
            db.Add(new ServiceMaterialDecision { RequestId = id, Version = version, Stage = ServiceMaterialReviewStage.Issue,
                Approved = approved, ReviewedById = actor, ReviewedAt = now, Note = reason });
            header.Status = approved ? ServiceMaterialStatus.Issued : ServiceMaterialStatus.IssueReturned;
            header.Revision++;
            await db.SaveChangesAsync(ct);
        }
        var detail = await DetailAsync(jobId, id, ct);
        await transaction.CommitAsync(ct);
        return detail;
    }

    private async Task RequirePickupAsync(ServiceJob job, CancellationToken ct)
    {
        RequireActiveJob(job);
        await TechnicianCalendar.LockEmployeeAsync(db, job.TechnicianId, ct);
        if (await db.Set<InstallationTrip>().AnyAsync(t => t.TechnicianId == job.TechnicianId &&
                t.DepartedAt != null && t.ReturnedAt == null, ct) ||
            await ConsultationRepository.EngineerVisits(db, job.TechnicianId)
                .AnyAsync(v => v.DepartedAt != null && v.ReturnedAt == null && v.WorkStatus != "COMPLETED", ct))
            throw new ConflictException("Kỹ thuật viên còn chuyến chưa xác nhận về HQ.");
    }

    private Task<Dictionary<int, int>> QuantitiesAsync(int id, int version, CancellationToken ct) =>
        db.Set<ServiceMaterialLine>().Where(l => l.RequestId == id && l.Version == version)
            .ToDictionaryAsync(l => l.ProductId, l => l.Quantity, ct);

    private sealed record SelectedSerial(ServiceMaterialSerial Claim, string Code);

    private Task<SelectedSerial[]> SelectedAsync(int id, int version, CancellationToken ct) =>
        (from claim in db.Set<ServiceMaterialSerial>()
         join device in db.Set<InventoryDevice>() on claim.InventoryDeviceId equals device.Id
         where claim.RequestId == id && claim.Version == version
         select new SelectedSerial(claim, device.DeviceCode)).ToArrayAsync(ct);

    private async Task<Dictionary<string, InventoryDevice>> ValidateSerialsAsync(Dictionary<int, int> quantities,
        MaterialSerialInput[] serials, int? ownRequestId, CancellationToken ct)
    {
        var counts = serials.GroupBy(s => s.ProductId).ToDictionary(g => g.Key, g => g.Count());
        if (counts.Count != quantities.Count || quantities.Any(q => counts.GetValueOrDefault(q.Key) != q.Value))
            throw new ConflictException("Danh sách serial phải khớp từng SKU và số lượng đã duyệt.");
        var typeIds = quantities.Keys.ToArray();
        var products = await RentalStock.LockTypesAsync(db, typeIds, ct);
        if (products.Count != typeIds.Length || products.Any(p => !p.Active))
            throw new ConflictException("Có SKU đã ngừng hoạt động. Vui lòng kiểm tra lại phiếu.");
        var codes = serials.Select(s => s.Serial).ToArray();
        var devices = await db.Set<InventoryDevice>().FromSqlInterpolated(
            $"""SELECT * FROM inventory_devices WHERE "DeviceCode" = ANY({codes}) AND "ProductId" = ANY({typeIds}) ORDER BY "Id" FOR UPDATE""")
            .ToDictionaryAsync(d => d.DeviceCode, ct);
        var ids = devices.Values.Select(d => d.Id).ToArray();
        var claimed = (await RentalStock.ClaimedDeviceIds(db, serviceRequestId: ownRequestId)
            .Where(id => ids.Contains(id)).ToArrayAsync(ct)).ToHashSet();
        foreach (var input in serials)
        {
            if (!devices.TryGetValue(input.Serial, out var device) || device.ProductId != input.ProductId)
                throw new ConflictException($"Serial {input.Serial} không có trong kho của SKU đã chọn.");
            if (device.Status != InventoryDeviceStatus.Available || claimed.Contains(device.Id))
                throw new ConflictException($"Serial {input.Serial} đã được giữ, đã xuất hoặc không còn khả dụng.");
        }
        return devices;
    }
}

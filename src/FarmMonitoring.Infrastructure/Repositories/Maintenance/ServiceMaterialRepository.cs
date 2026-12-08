using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class ServiceMaterialRepository(AppDbContext db) : IServiceMaterialRepository
{
    private IQueryable<ServiceMaterialRequest> Requests(int jobId) =>
        db.Set<ServiceMaterialRequest>().AsNoTracking().Where(request => request.JobId == jobId);

    public async Task<PagedResult<ServiceMaterialSummary>> ListAsync(int jobId, int actor, PageQuery query, CancellationToken ct)
    {
        await ServiceJobStaffAccess.GetAsync(db, actor, jobId, false, ct);
        var rows = Requests(jobId);
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ServiceMaterialSummary(x.Id, jobId, x.ClientRequestId, x.Revision, x.Status.ToString()))
            .ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }

    public async Task<ServiceMaterialDetail> GetAsync(int jobId, int id, int actor, CancellationToken ct)
    {
        await ServiceJobStaffAccess.GetAsync(db, actor, jobId, false, ct);
        var request = await Requests(jobId).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy phiếu vật tư trong công việc này.");
        return await DetailAsync(request, ct);
    }

    public async Task<(ServiceMaterialDetail Detail, bool Created)> SubmitAsync(int jobId, int actor, CreateServiceMaterialRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await ServiceJobStaffAccess.GetAsync(db, actor, jobId, true, ct, technicianOnly: true);
        var header = await Requests(jobId).SingleOrDefaultAsync(x => x.ClientRequestId == request.RequestId, ct);
        if (header is not null)
        {
            var existing = await DetailAsync(header, ct);
            var original = existing.Versions.First(v => v.Version == 1);
            var quantities = original.Lines.Select(line => new MaterialQuantity(line.ProductId, line.Quantity));
            if (original.Reason != request.Reason || !quantities.SequenceEqual(request.Lines))
                throw new ConflictException("Khóa gửi đã dùng cho phiếu vật tư có nội dung khác.");
            await transaction.CommitAsync(ct);
            return (existing, false);
        }

        if (job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK))
            throw new ConflictException("Chỉ gửi được phiếu vật tư khi công việc đang thực hiện hoặc làm lại.");
        var productIds = request.Lines.Select(line => line.ProductId).ToArray();
        var products = await RentalStock.LockTypesAsync(db, productIds, ct);
        if (products.Count != productIds.Length || products.Any(product => !product.Active))
            throw new BusinessRuleException("Có SKU không tồn tại hoặc đã ngừng hoạt động. Vui lòng chọn lại.");

        header = new ServiceMaterialRequest { JobId = jobId, ClientRequestId = request.RequestId, Status = ServiceMaterialStatus.QuantityPending };
        db.Add(header);
        await db.SaveChangesAsync(ct);
        db.Add(new ServiceMaterialVersion { RequestId = header.Id, Version = 1, SubmittedById = actor, Reason = request.Reason });
        db.AddRange(request.Lines.Select(line => new ServiceMaterialLine
        {
            RequestId = header.Id, Version = 1, ProductId = line.ProductId, Quantity = line.Quantity
        }));
        await db.SaveChangesAsync(ct);
        var detail = await DetailAsync(header, ct);
        await transaction.CommitAsync(ct);
        return (detail, true);
    }

    private async Task<ServiceMaterialDetail> DetailAsync(ServiceMaterialRequest request, CancellationToken ct)
    {
        var versions = await db.Set<ServiceMaterialVersion>().AsNoTracking().Where(v => v.RequestId == request.Id)
            .OrderBy(v => v.Version)
            .Select(v => new ServiceMaterialVersionResponse(v.Version, v.SubmittedById, v.SubmittedAt, v.Reason,
                (from line in db.Set<ServiceMaterialLine>()
                 join product in db.Set<InventoryDeviceType>() on line.ProductId equals product.Id
                 where line.RequestId == v.RequestId && line.Version == v.Version
                 orderby line.ProductId
                 select new ServiceMaterialLineResponse(line.ProductId, product.Sku, product.Title, line.Quantity)).ToArray()))
            .ToArrayAsync(ct);
        return new(request.Id, request.JobId, request.ClientRequestId, request.Revision, request.Status.ToString(), versions);
    }
}

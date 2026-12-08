using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ServiceMaterialRepository(AppDbContext db, TimeProvider clock) : IServiceMaterialRepository
{
    private IQueryable<ServiceMaterialRequest> Requests(int jobId) =>
        db.Set<ServiceMaterialRequest>().AsNoTracking().Where(request => request.JobId == jobId);

    public async Task<IReadOnlyList<ServiceMaterialProduct>> ProductsAsync(int jobId, int actor, CancellationToken ct)
    {
        await ServiceJobStaffAccess.GetAsync(db, actor, jobId, false, ct, ServiceJobStaffRole.AssignedTechnician);
        return await db.Set<InventoryDeviceType>().AsNoTracking().Where(p => p.Active)
            .OrderBy(p => p.Title).ThenBy(p => p.Id)
            .Select(p => new ServiceMaterialProduct(p.Id, p.Sku, p.Title)).ToArrayAsync(ct);
    }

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
        return await DetailAsync(jobId, id, ct);
    }

    public async Task<(ServiceMaterialDetail Detail, bool Created)> SubmitAsync(int jobId, int actor, CreateServiceMaterialRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await ServiceJobStaffAccess.GetAsync(db, actor, jobId, true, ct, ServiceJobStaffRole.AssignedTechnician);
        var header = await Requests(jobId).SingleOrDefaultAsync(x => x.ClientRequestId == request.RequestId, ct);
        if (header is not null)
        {
            var existing = await DetailAsync(jobId, header.Id, ct);
            var original = existing.Versions.First(v => v.Version == 1);
            var quantities = original.Lines.Select(line => new MaterialQuantity(line.ProductId, line.Quantity));
            if (original.Reason != request.Reason || !quantities.SequenceEqual(request.Lines))
                throw new ConflictException("Khóa gửi đã dùng cho phiếu vật tư có nội dung khác.");
            await transaction.CommitAsync(ct);
            return (existing, false);
        }

        RequireActiveJob(job);
        header = new ServiceMaterialRequest { JobId = jobId, VisitNumber = job.VisitNumber, ClientRequestId = request.RequestId, Status = ServiceMaterialStatus.QuantityPending };
        db.Add(header);
        await db.SaveChangesAsync(ct);
        await AddVersionAsync(header.Id, 1, actor, request, ct);
        await db.SaveChangesAsync(ct);
        var detail = await DetailAsync(jobId, header.Id, ct);
        await transaction.CommitAsync(ct);
        return (detail, true);
    }

    public async Task<ServiceMaterialDetail> ReviewAsync(int jobId, int id, int actor, ReviewMaterialQuantity review, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await ServiceJobStaffAccess.GetAsync(db, actor, jobId, true, ct, ServiceJobStaffRole.Administrator);
        var header = await ForVersionAsync(jobId, id, review.ExpectedVersion, ct);
        var reason = review.Reason?.Trim() ?? "";
        var approved = review.Approve!.Value;
        var previous = await db.Set<ServiceMaterialDecision>().AsNoTracking().SingleOrDefaultAsync(d =>
            d.RequestId == id && d.Version == review.ExpectedVersion && d.Stage == ServiceMaterialReviewStage.Quantity, ct);
        if (previous is not null)
        {
            if (previous.ReviewedById != actor || previous.Approved != approved || previous.Note != reason)
                throw new ConflictException("Phiên bản này đã có quyết định duyệt lượng. Vui lòng tải lại phiếu.");
        }
        else
        {
            RequireActiveJob(job);
            if (header.Status != ServiceMaterialStatus.QuantityPending)
                throw new ConflictException("Phiếu không còn chờ duyệt số lượng.");
            if (approved)
            {
                var demand = await db.Set<ServiceMaterialLine>().Where(l => l.RequestId == id && l.Version == review.ExpectedVersion)
                    .ToDictionaryAsync(l => l.ProductId, l => l.Quantity, ct);
                await RentalStock.CheckDemandAsync(db, demand, ct);
            }
            db.Add(new ServiceMaterialDecision { RequestId = id, Version = review.ExpectedVersion, Stage = ServiceMaterialReviewStage.Quantity,
                Approved = approved, Note = reason, ReviewedById = actor });
            header.Status = approved ? ServiceMaterialStatus.QuantityApproved : ServiceMaterialStatus.QuantityReturned;
            header.Revision++;
            await db.SaveChangesAsync(ct);
        }
        var detail = await DetailAsync(jobId, id, ct);
        await transaction.CommitAsync(ct);
        return detail;
    }

    public async Task<ServiceMaterialDetail> ReviseAsync(int jobId, int id, int actor, ReviseServiceMaterialRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await ServiceJobStaffAccess.GetAsync(db, actor, jobId, true, ct, ServiceJobStaffRole.AssignedTechnician);
        var header = await ForVersionAsync(jobId, id, request.ExpectedVersion, ct);
        RequireActiveJob(job);
        if (header.Status != ServiceMaterialStatus.QuantityReturned)
            throw new ConflictException("Chỉ được sửa phiếu đã trả ở bước duyệt số lượng.");
        await AddVersionAsync(id, request.ExpectedVersion + 1, actor, request, ct);
        header.Status = ServiceMaterialStatus.QuantityPending;
        header.Revision++;
        await db.SaveChangesAsync(ct);
        var detail = await DetailAsync(jobId, id, ct);
        await transaction.CommitAsync(ct);
        return detail;
    }

    private async Task<ServiceMaterialRequest> ForVersionAsync(int jobId, int id, int expectedVersion, CancellationToken ct)
    {
        var (header, latest) = await CurrentAsync(jobId, id, ct);
        if (latest != expectedVersion)
            throw new ConflictException("Phiên bản đề nghị đã thay đổi. Vui lòng tải lại phiếu.");
        return header;
    }

    private async Task<(ServiceMaterialRequest Header, int Version)> CurrentAsync(int jobId, int id, CancellationToken ct)
    {
        var header = await db.Set<ServiceMaterialRequest>().SingleOrDefaultAsync(x => x.JobId == jobId && x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy phiếu vật tư trong công việc này.");
        var latest = await db.Set<ServiceMaterialVersion>().Where(x => x.RequestId == id).MaxAsync(x => x.Version, ct);
        return (header, latest);
    }

    private async Task AddVersionAsync(int id, int version, int actor, ServiceMaterialProposal proposal, CancellationToken ct)
    {
        var productIds = proposal.Lines.Select(line => line.ProductId).ToArray();
        var products = await RentalStock.LockTypesAsync(db, productIds, ct);
        if (products.Count != productIds.Length || products.Any(product => !product.Active))
            throw new BusinessRuleException("Có SKU không tồn tại hoặc đã ngừng hoạt động. Vui lòng chọn lại.");
        db.Add(new ServiceMaterialVersion { RequestId = id, Version = version, SubmittedById = actor, Reason = proposal.Reason.Trim() });
        db.AddRange(proposal.Lines.Select(line => new ServiceMaterialLine
        {
            RequestId = id, Version = version, ProductId = line.ProductId, Quantity = line.Quantity
        }));
    }

    private static void RequireActiveJob(ServiceJob job)
    {
        if (job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK))
            throw new ConflictException("Chỉ gửi được phiếu vật tư khi công việc đang thực hiện hoặc làm lại.");
    }

    private async Task<ServiceMaterialDetail> DetailAsync(int jobId, int id, CancellationToken ct)
    {
        return await Requests(jobId).Where(h => h.Id == id)
            .Select(h => new ServiceMaterialDetail(h.Id, h.JobId, h.ClientRequestId, h.Revision, h.Status.ToString(),
                db.Set<ServiceMaterialVersion>().Where(v => v.RequestId == h.Id).OrderBy(v => v.Version)
                    .Select(v => new ServiceMaterialVersionResponse(v.Version, v.SubmittedById, v.SubmittedAt, v.Reason,
                        (from line in db.Set<ServiceMaterialLine>()
                         join product in db.Set<InventoryDeviceType>() on line.ProductId equals product.Id
                         where line.RequestId == v.RequestId && line.Version == v.Version
                         orderby line.ProductId
                         select new ServiceMaterialLineResponse(line.ProductId, product.Sku, product.Title, line.Quantity,
                             (from claim in db.Set<ServiceMaterialSerial>()
                              join device in db.Set<InventoryDevice>() on claim.InventoryDeviceId equals device.Id
                              where claim.RequestId == line.RequestId && claim.Version == line.Version && claim.ProductId == line.ProductId
                              orderby device.DeviceCode
                              select new MaterialSerialResponse(claim.Id, device.Id, device.DeviceCode, claim.SelectedById,
                                  claim.SelectedAt, claim.ReleasedAt, db.Set<StockMovement>()
                                      .Where(m => m.ServiceMaterialSerialId == claim.Id && m.Status == InventoryDeviceStatus.Issued)
                                      .Select(m => (int?)m.Id).FirstOrDefault())).ToArray())).ToArray(),
                        db.Set<ServiceMaterialDecision>().Where(d => d.RequestId == v.RequestId && d.Version == v.Version &&
                            d.Stage == ServiceMaterialReviewStage.Quantity)
                            .Select(d => new MaterialQuantityDecision(d.Approved, d.Note, d.ReviewedById, d.ReviewedAt))
                            .SingleOrDefault(),
                        db.Set<ServiceMaterialDecision>().Where(d => d.RequestId == v.RequestId && d.Version == v.Version &&
                            d.Stage == ServiceMaterialReviewStage.Issue)
                            .Select(d => new MaterialQuantityDecision(d.Approved, d.Note, d.ReviewedById, d.ReviewedAt))
                            .SingleOrDefault())).ToArray(),
                db.Set<ServiceMaterialDisposition>().Where(d => d.RequestId == h.Id)
                    .Select(d => new MaterialDispositionResponse(d.Kind.ToString(), d.ActorId, d.RecordedAt, d.Reason))
                    .SingleOrDefault())).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy phiếu vật tư trong công việc này.");
    }
}

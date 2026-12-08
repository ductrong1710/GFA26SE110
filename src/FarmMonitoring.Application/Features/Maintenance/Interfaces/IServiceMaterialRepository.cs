using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;

namespace FarmMonitoring.Application.Interfaces;

public interface IServiceMaterialRepository
{
    Task<IReadOnlyList<ServiceMaterialProduct>> ProductsAsync(int jobId, int actor, CancellationToken ct);
    Task<ServiceMaterialDetail> CancelAsync(int jobId, int id, int actor, CancelServiceMaterial request, CancellationToken ct);
    Task<(ServiceMaterialDetail Detail, bool Created)> SubmitAsync(int jobId, int actor, CreateServiceMaterialRequest request, CancellationToken ct);
    Task<PagedResult<ServiceMaterialSummary>> ListAsync(int jobId, int actor, PageQuery query, CancellationToken ct);
    Task<ServiceMaterialDetail> GetAsync(int jobId, int id, int actor, CancellationToken ct);
    Task<ServiceMaterialDetail> ReviseAsync(int jobId, int id, int actor, ReviseServiceMaterialRequest request, CancellationToken ct);
    Task<ServiceMaterialDetail> ReviewAsync(int jobId, int id, int actor, ReviewMaterialQuantity review, CancellationToken ct);
    Task<ServiceMaterialDetail> SelectSerialsAsync(int jobId, int id, int actor, SelectMaterialSerials request, CancellationToken ct);
    Task<ServiceMaterialDetail> ReviewIssueAsync(int jobId, int id, int actor, ReviewMaterialQuantity review, CancellationToken ct);
}

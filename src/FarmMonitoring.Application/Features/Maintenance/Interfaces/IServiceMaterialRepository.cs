using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;

namespace FarmMonitoring.Application.Interfaces;

public interface IServiceMaterialRepository
{
    Task<(ServiceMaterialDetail Detail, bool Created)> SubmitAsync(int jobId, int actor, CreateServiceMaterialRequest request, CancellationToken ct);
    Task<PagedResult<ServiceMaterialSummary>> ListAsync(int jobId, int actor, PageQuery query, CancellationToken ct);
    Task<ServiceMaterialDetail> GetAsync(int jobId, int id, int actor, CancellationToken ct);
}

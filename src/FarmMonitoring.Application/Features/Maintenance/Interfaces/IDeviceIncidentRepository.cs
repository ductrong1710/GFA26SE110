using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;
public interface IDeviceIncidentRepository
{
    Task<PagedResult<DeviceIncidentSummary>> ListAsync(int actorId, PageQuery query, CancellationToken ct);
    Task<DeviceIncidentDetail> GetAsync(int id, int actorId, CancellationToken ct);
    Task<PagedResult<EligibleIncidentAssignment>> EligibleAssignmentsAsync(int id, PageQuery query, CancellationToken ct);
    Task<PagedResult<ReportableContract>> ReportableContractsAsync(int actorId, PageQuery query, DateTimeOffset now, CancellationToken ct);
    Task<ReportableContractDevices> ReportableDevicesAsync(int actorId, int contractId, DateTimeOffset now, CancellationToken ct);
    Task<(int Id, bool Created)> CreateAsync(int actorId, CreateDeviceIncidentRequest request, List<EvidenceImage> images,
        string? payloadHash, DateTimeOffset now, CancellationToken ct);
}

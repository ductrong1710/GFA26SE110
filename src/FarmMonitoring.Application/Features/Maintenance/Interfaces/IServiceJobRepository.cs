using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;

namespace FarmMonitoring.Application.Interfaces;
public interface IServiceJobRepository
{
    Task<PagedResult<ServiceJobSummary>> ListAsync(int actorId, PageQuery query, CancellationToken ct);
    Task<ServiceJobDetail> GetAsync(int id, int actorId, CancellationToken ct);
    Task<int> AssignAsync(int id, bool create, int actorId, ServiceJobAssignmentRequest request, DateTimeOffset now, CancellationToken ct);
    Task<ServiceVisitView[]> VisitsAsync(int id, int actor, CancellationToken ct);
    Task ProgressAsync(int id, int number, int actor, ServiceVisitProgress request, CancellationToken ct);
    Task ReceiveAsync(int id, int number, int device, int actor, ServiceVisitReceipt receipt, CancellationToken ct);
    Task ReturnVisitAsync(int id, int number, int actor, ServiceVisitReturn request, CancellationToken ct);
    Task RespondAsync(int id, int actorId, ServiceJobResponseRequest request, CancellationToken ct);
    Task ExpireInvitationsAsync(DateTimeOffset now, CancellationToken ct);
    Task StartAsync(int id, int actorId, int expectedRevision, DateTimeOffset now, CancellationToken ct);
}

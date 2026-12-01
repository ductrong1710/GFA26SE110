using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IInstallationRepository
{
    Task<PagedResult<InstallationSummary>> ListAsync(int actorId, bool admin, bool engineer, InstallationRequestQuery query, CancellationToken ct);
    Task<PagedResult<AdminInstallationRequestRow>> ListAdminRequestsAsync(InstallationAdminListQuery query, CancellationToken ct);
    Task<PagedResult<AdminInstallationReportRow>> ListAdminReportsAsync(InstallationAdminListQuery query, CancellationToken ct);
    Task<AdminInstallationReportRow?> GetAdminReportAsync(int jobId, int reportId, CancellationToken ct);
    Task<PagedResult<AdminInstallationAcceptanceRow>> ListAdminAcceptancesAsync(InstallationAdminListQuery query, CancellationToken ct);
    Task<InstallationRequest?> GetAsync(int id, CancellationToken ct);
    Task<InstallationAssignment?> GetAssignmentAsync(int id, CancellationToken ct);
    Task<int?> GetZoneExpansionIdAsync(int proposalId, CancellationToken ct);
    Task<DossierPayment?> GetPaymentAsync(int proposalId, CancellationToken ct);
    Task ReviewAsync(int id, int actorId, bool approve, string note, DateTimeOffset now, CancellationToken ct);
}

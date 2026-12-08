using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class OfflineCollectionRepository(AppDbContext db) : IOfflineCollectionRepository
{
    public Task<OfflineCollectionGrant?> FindAsync(Guid id, CancellationToken ct) =>
        db.OfflineCollectionGrants.SingleOrDefaultAsync(x => x.Id == id, ct);

    public Task<OfflineCollectionGrant?> FindForSessionAsync(int gatewayId, int missionId, Guid bootSessionId,
        Guid timeAnchorId, CancellationToken ct) => db.OfflineCollectionGrants.SingleOrDefaultAsync(x =>
            x.GatewayId == gatewayId && x.MissionId == missionId && x.BootSessionId == bootSessionId &&
            x.TimeAnchorId == timeAnchorId, ct);

    public Task AddAsync(OfflineCollectionGrant grant, CancellationToken ct) =>
        db.OfflineCollectionGrants.AddAsync(grant, ct).AsTask();

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    public Task<bool> IsGatewayActiveUavAsync(int gatewayId, CancellationToken ct) =>
        db.Gateways.AnyAsync(x => x.Id == gatewayId && x.GatewayType == GatewayTypes.Uav && x.IsActive, ct);

    public Task<OfflineSerialInstallation?> FindSerialInstallationAsync(int setupId, int serialId, CancellationToken ct) =>
        db.Set<InstallationDeviceSetup>().Where(s => s.Id == setupId && s.StockSerialId == serialId)
            .Select(s => new OfflineSerialInstallation(s.ReleasedAt)).SingleOrDefaultAsync(ct);

    public Task<bool> IsRegistrationValidAtAsync(int registrationId, int gatewayId, int sensorGatewayId,
        int sensorNodeId, DateTimeOffset at, DateTimeOffset? removalUnderReview, CancellationToken ct) =>
        db.GatewaySensorRegistrations.AnyAsync(x => x.Id == registrationId && x.UavGatewayId == gatewayId &&
            x.SensorGatewayId == sensorGatewayId && x.SensorNodeId == sensorNodeId && x.RegisteredAt <= at &&
            (x.RevokedAt == null || at < x.RevokedAt || x.RevokedAt == removalUnderReview && x.RegisteredAt < removalUnderReview), ct);
}

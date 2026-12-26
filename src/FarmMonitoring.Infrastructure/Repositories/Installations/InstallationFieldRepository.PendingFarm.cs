using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    // Inactivity alone cannot distinguish a newly provisioned Farm from a disabled one.
    // Only the original paid installation may use this pre-acceptance path.
    private async Task<bool> PendingFarmTargetAsync(Scope scope, InstallationGatewayConfiguration cluster,
        InstallationDeviceSetup board, int zoneId, int pi, CancellationToken ct)
    {
        var request = scope.Request;
        var job = scope.Job;
        if (!environment.AllowsInstallationGroundTests() ||
            !scope.Technician || scope.Expansion != null || scope.Crop != null ||
            job.Status != InstallationJobStatus.IN_PROGRESS || request.Status != InstallationRequestStatus.APPROVED ||
            request.RentalSupplementId != null || request.CropConversionEstimateId != null ||
            request.Proposal is not { Status: ProposalStatus.SUBMITTED, ApprovedRentalFarmJson: not null,
                ApprovedRentalZonesJson: not null, SourceReportId: not null } ||
            request.SurveyZoneLinksJson == null || !Read<Dictionary<int, int>>(request.SurveyZoneLinksJson).ContainsValue(zoneId) ||
            cluster.SavedByUserId != job.TechnicianId || cluster.Registration.UavGatewayId != pi ||
            board.StockSerial.FieldUnavailableAt != null || board.ServicePlanId != null)
            return false;

        var snapshot = Read<FieldClusterConfiguration>(cluster.PayloadJson);
        if (snapshot.CommissioningScope != "GROUND_COMMISSIONING" || snapshot.MountedUavId.HasValue ||
            !snapshot.WiringValidated || snapshot.SensorGatewaySerial != board.StockSerial.Device.DeviceCode) return false;

        // Evaluate the same predicates in one statement, including the most recent trip only.
        var ids = snapshot.Sensors.Select(x => x.SetupId).Append(board.Id).ToArray();
        var trip = Trips.Where(x => x.JobId == job.Id).OrderByDescending(x => x.Number).Take(1);
        var receivers = GroundPiSetups();
        var installed = ConnectionSetups(request.FarmId);
        return await db.Set<ElectronicRental>().AnyAsync(x => x.RequestId == request.Id && x.ProposalId == request.ProposalId &&
            receivers.Any(r => r.Id == cluster.UavGatewaySetupId && r.GatewayId == pi &&
                r.StockSerial.Report.JobId == job.Id && r.FarmId == request.FarmId) &&
            trip.Any(t => t.InstallationStartedAt != null && t.InstallationCompletedAt == null && t.ReturnedAt == null &&
                t.TechnicianId == job.TechnicianId) &&
            installed.Count(s => ids.Contains(s.Id) && s.ZoneId == zoneId && s.StockSerial.Report.JobId == job.Id &&
                s.StockSerial.FieldUnavailableAt == null && !Faults.Any(f => f.StockSerialId == s.StockSerialId)) == ids.Length &&
            x.Proposal.Consultation.FarmId == request.FarmId && x.Proposal.Consultation.OwnerId == request.OwnerId &&
            x.CancellationJson == null && x.ActivatedAt == null && x.AcceptanceId == null && x.RentalContractId == null &&
            !db.RentalContracts.Any(c => c.FarmId == request.FarmId) &&
            db.UserFarms.Any(owner => owner.FarmId == request.FarmId && owner.UserId == request.OwnerId &&
                owner.User.IsActive && owner.User.UserRoles.Any(r => r.Role.Name == RoleNames.FarmOwner)) &&
            db.GatewayCredentials.Any(c => c.GatewayId == pi && c.IsActive && c.RevokedAt == null), ct);
    }
}

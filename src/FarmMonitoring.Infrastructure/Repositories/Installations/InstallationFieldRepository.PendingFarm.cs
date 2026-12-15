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
        if (!string.Equals(environment?.EnvironmentName, "Testing", StringComparison.OrdinalIgnoreCase) ||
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
            !snapshot.WiringValidated || snapshot.SensorGatewaySerial != board.StockSerial.Device.DeviceCode ||
            !await GroundPiSetups().AnyAsync(x => x.Id == cluster.UavGatewaySetupId && x.GatewayId == pi &&
                x.StockSerial.Report.JobId == job.Id && x.FarmId == request.FarmId, ct)) return false;
        var trip = await Trips.AsNoTracking().Where(x => x.JobId == job.Id).OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct);
        if (trip?.InstallationStartedAt == null || trip.InstallationCompletedAt != null || trip.ReturnedAt != null ||
            trip.TechnicianId != job.TechnicianId) return false;

        var ids = snapshot.Sensors.Select(x => x.SetupId).Append(board.Id).ToArray();
        if (await ConnectionSetups(request.FarmId).CountAsync(x => ids.Contains(x.Id) && x.ZoneId == zoneId &&
            x.StockSerial.Report.JobId == job.Id && x.StockSerial.FieldUnavailableAt == null &&
            !Faults.Any(f => f.StockSerialId == x.StockSerialId), ct) != ids.Length) return false;
        return await db.Set<ElectronicRental>().AnyAsync(x => x.RequestId == request.Id && x.ProposalId == request.ProposalId &&
                x.Proposal.Consultation.FarmId == request.FarmId && x.Proposal.Consultation.OwnerId == request.OwnerId &&
                x.CancellationJson == null && x.ActivatedAt == null && x.AcceptanceId == null && x.RentalContractId == null, ct) &&
            !await db.RentalContracts.AnyAsync(x => x.FarmId == request.FarmId, ct) &&
            await db.UserFarms.AnyAsync(x => x.FarmId == request.FarmId && x.UserId == request.OwnerId &&
                x.User.IsActive && x.User.UserRoles.Any(r => r.Role.Name == RoleNames.FarmOwner), ct) &&
            await db.GatewayCredentials.AnyAsync(x => x.GatewayId == pi && x.IsActive && x.RevokedAt == null, ct);
    }
}

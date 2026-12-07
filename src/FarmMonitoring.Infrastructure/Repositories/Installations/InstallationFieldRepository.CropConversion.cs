using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private IQueryable<InstallationStockSerial> CropReturns(Scope scope)
    {
        var serials = db.Set<InstallationStockSerial>().Where(x => x.ReleasedAt == null && x.Device.Status == InventoryDeviceStatus.Issued);
        if (scope.Crop is not { Conversion.Status: CropConversionStatus.Completed } work)
            return serials.Where(x => false);
        var removed = work.Plan.Items.Where(x => x.Action is CropConversionAction.Remove or CropConversionAction.Replace)
            .Select(x => x.Before!.SetupId).ToArray();
        return serials.Where(x => db.Set<RentalInstalledSerial>().Any(link => link.RentalZoneId == work.Conversion.RentalZoneId &&
            removed.Contains(link.SetupId) && link.Setup.StockSerialId == x.Id && link.Setup.ReleasedAt == work.Conversion.CompletedAt) &&
            !Setups.Any(setup => setup.StockSerialId == x.Id && setup.ReleasedAt == null));
    }

    private static CropFieldRequirement[] CropRequirements(CropConversionInstallation.Work work) =>
        work.Plan.Items.Where(x => x.Action is CropConversionAction.Remove or CropConversionAction.Replace or CropConversionAction.Relocate)
            .Select(x => new CropFieldRequirement(x.Before!.SetupId, x.Action.ToString(), x.Before.Serial, x.Before.Name,
                x.Before.Latitude, x.Before.Longitude)).ToArray();

    private static void ValidateCropActions(Layout layout, CropFieldAction[]? actions)
    {
        if (actions is not { Length: > 0 }) return;
        if (layout.Crop is not { } work || actions.Length > 1000 || actions.Any(x => x is null) ||
            actions.Select(x => x.SetupId).Distinct().Count() != actions.Length)
            throw new ValidationException("Mỗi thiết bị hiện hữu chỉ được xác nhận một lần cho công tác chuyển đổi.");
        var requirements = CropRequirements(work).ToDictionary(x => x.SetupId);
        foreach (var action in actions)
        {
            if (!requirements.TryGetValue(action.SetupId, out var requirement) ||
                action.Note?.Trim() is not { Length: > 0 and <= 2000 } || action.Note.Contains('\0'))
                throw new ValidationException("Nhập kết quả kiểm tra cho đúng thiết bị trên phương án chuyển đổi.");
            if (requirement.Action == nameof(CropConversionAction.Relocate))
            {
                if (action.Latitude is not decimal lat || action.Longitude is not decimal lng ||
                    layout.Zones.Single().Boundary is not { } boundary || !BoundaryGeometry.Covers(boundary, lat, lng) ||
                    (lat == requirement.Latitude && lng == requirement.Longitude))
                    throw new ValidationException("Tọa độ di chuyển phải khác điểm ban đầu và nằm trong ranh giới Zone.");
            }
            else if (action.Latitude is not null || action.Longitude is not null)
                throw new ValidationException("Chỉ ghi tọa độ mới cho thiết bị di chuyển.");
        }
    }

    private Task<bool> CropConfigurationReadyAsync(CropConversionInstallation.Work work, FieldDevice[] devices,
        CropFieldAction[]? actions, CancellationToken ct) =>
        CropConversionInstallation.ConfigurationReadyAsync(db, work,
            devices.Where(x => x.LineId.HasValue).Select(x => x.SerialId).ToArray(), actions ?? [], ct);
}

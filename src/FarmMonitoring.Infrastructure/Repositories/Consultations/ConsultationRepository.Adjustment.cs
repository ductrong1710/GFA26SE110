using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository
{
    private Task<RentalAdjustment?> OpenAdjustmentAsync(int consultationId, CancellationToken ct) =>
        db.Set<RentalAdjustment>().SingleOrDefaultAsync(x => x.ConsultationId == consultationId &&
            x.Status != RentalAdjustmentStatus.COMPLETED, ct);

    private async Task EnsureAdjustmentAssignmentAsync(Consultation lead, RentalAdjustment adjustment,
        RentalAdjustmentStatus expected, CancellationToken ct)
    {
        if (adjustment.Status != expected || lead.Status is ConsultationStatus.CANCELLED or ConsultationStatus.COMPLETED)
            throw new ConflictException("Yêu cầu chưa ở trạng thái có thể phân công hoặc tiếp nhận điều chỉnh.");
        var work = await db.Set<SiteVisitProposal>().Where(x => x.ConsultationId == lead.Id)
            .OrderByDescending(x => x.Revision).Select(x => x.WorkStatus).FirstOrDefaultAsync(ct);
        if (work is "WAITING_RETURN" or "RETURNING")
            throw new ConflictException("Chờ kỹ sư hoàn thành chuyến về.");
        if (!await db.DeviceProposals.AnyAsync(x => x.Id == adjustment.SourceProposalId && x.ConsultationId == lead.Id &&
                x.SourceReportId == adjustment.SourceReportId && x.Status == ProposalStatus.SUPERSEDED && x.DepositConfirmedAt == null, ct) ||
            await db.Set<RentalStockHold>().AnyAsync(x => x.DeviceProposalId == adjustment.SourceProposalId && x.Status != RentalStockHoldStatus.Released, ct) ||
            await db.Set<PayOsTransaction>().AnyAsync(x => x.RentalProposal != null && x.RentalProposal.ConsultationId == lead.Id &&
                (x.PaidAt != null || x.Status == "PENDING" || x.Status == "CREATING" ||
                 x.Status == "SUCCEEDED" || x.Status == "RECONCILIATION_REQUIRED"), ct) ||
            await db.InstallationRequests.AnyAsync(x => x.Proposal.ConsultationId == lead.Id, ct))
            throw new ConflictException("Phương án nguồn, giữ kho hoặc giao dịch cần được kiểm tra trước khi điều chỉnh.");
    }

    private async Task<OnlineConsultationReport> AdjustmentSourceAsync(RentalAdjustment adjustment, CancellationToken ct) =>
        await db.Set<OnlineConsultationReport>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == adjustment.SourceReportId &&
            x.ConsultationId == adjustment.ConsultationId && x.Status == OnlineReportStatus.Approved, ct)
        ?? throw new ConflictException("Không tìm thấy báo cáo nguồn đã duyệt.");

    private async Task CreateAdjustmentDraftAsync(Consultation lead, RentalAdjustment adjustment, int engineerId,
        DateTimeOffset now, CancellationToken ct)
    {
        if (adjustment.DraftReportId != null)
            throw new ConflictException("Yêu cầu đã có bản nháp điều chỉnh.");
        var source = await AdjustmentSourceAsync(adjustment, ct);
        var latest = await db.Set<OnlineConsultationReport>().Where(x => x.ConsultationId == lead.Id)
            .OrderByDescending(x => x.Revision).FirstAsync(ct);
        if (latest.Id != source.Id) throw new ConflictException("Báo cáo nguồn không còn là phiên bản mới nhất.");
        var original = ReadContent(source);
        var content = original with { DraftStep = 1, DraftSavedAt = now, DraftEditor = null, RentalPricesConfirmed = false,
            Zones = original.Zones.Select(zone => zone.CropFlexSnapshot is not { } snapshot ? zone :
                zone with { CropFlexSnapshot = null, CropFlex = new(snapshot.PackageCode, snapshot.PolicyVersionId,
                    snapshot.PolicyVersionCode, snapshot.PackageCode == "NONE" ? null :
                        new CropFlexTerms(snapshot.PackageRateBps, snapshot.SupportRateBps, snapshot.SupportMultiplier)) }).ToArray() };
        var draft = new OnlineConsultationReport { ConsultationId = lead.Id, EngineerId = engineerId,
            Revision = latest.Revision + 1, Version = latest.Version + 1, Status = OnlineReportStatus.Draft,
            CreatedAt = now, ContentJson = JsonSerializer.Serialize(content, ReportJson) };
        db.Add(draft);
        await db.SaveChangesAsync(ct);
        adjustment.DraftReportId = draft.Id;
    }

    private static OnlineReportContent WithoutAdjustableFields(OnlineReportContent content) => content with
    {
        DraftStep = null, DraftSavedAt = null, DraftEditor = null, RentalPricesConfirmed = false, DevicePoints = null,
        Zones = content.Zones.Select(zone => zone with { DeviceRecommendations = null, RentalMonths = null,
            MonthlyRentalTotalVnd = null, EstimatedRentalTotalVnd = null, CropFlex = null, CropFlexSnapshot = null }).ToArray()
    };

    private async Task<OnlineReportContent> SaveAdjustmentContentAsync(RentalAdjustment adjustment,
        OnlineReportContent previous, OnlineReportContent draft, CancellationToken ct, bool confirmCurrentPrices)
    {
        var source = ReadContent(await AdjustmentSourceAsync(adjustment, ct));
        var canonical = OnlineReportService.Validate(source with { DraftEditor = null }, false);
        draft = draft with { VerificationVersion = source.VerificationVersion };
        if (draft.DraftEditor != null || JsonSerializer.Serialize(WithoutAdjustableFields(canonical), ReportJson) !=
            JsonSerializer.Serialize(WithoutAdjustableFields(draft), ReportJson))
            throw new ConflictException("Không thể sửa thông tin khảo sát, ảnh, ranh giới hoặc danh sách Zone nguồn.");

        var ids = draft.Zones.SelectMany(x => x.DeviceRecommendations ?? []).Select(x => x.PublicContentId).Distinct().ToArray();
        var catalog = await (from post in db.PublicContent.AsNoTracking()
                             join type in db.Set<InventoryDeviceType>() on post.InventoryDeviceTypeId equals (int?)type.Id
                             where ids.Contains(post.Id) && post.Published && post.Available && post.AllowRental &&
                                post.Kind == PublicContentKind.DEVICE && post.EstimatedMonthlyRentVnd > 0 && type.Active
                             select new OnlineReportDeviceRecommendation(post.Id, 1, null, type.Title, post.Revision,
                                 post.EstimatedMonthlyRentVnd, type.Sku, type.MeasurementsJson, type.TechnicalSpecifications, type.Id,
                                 type.DeploymentRole, type.DriverCode, type.SensorBoardCode))
                             .ToDictionaryAsync(x => x.PublicContentId!.Value, ct);
        var zones = new List<OnlineReportZone>();
        var previewPolicy = draft.Zones.Where((zone, index) => zone.CropFlex is { PackageCode: not "NONE" } &&
            zone.CropFlex.PackageCode != previous.Zones[index].CropFlex?.PackageCode).Any()
            ? await cropFlexPolicies.CurrentAsync(ct) : null;
        foreach (var (zone, index) in draft.Zones.Select((zone, index) => (zone, index)))
        {
            var oldZone = previous.Zones[index];
            var oldItems = (oldZone.DeviceRecommendations ?? []).Where(x => x.PublicContentId.HasValue)
                .ToDictionary(x => x.PublicContentId!.Value);
            var items = zone.DeviceRecommendations ?? [];
            if (items.Any(x => x.PublicContentId == null) || items.Select(x => x.PublicContentId).Distinct().Count() != items.Length)
                throw new FluentValidation.ValidationException("Chọn thiết bị thuê hợp lệ và không trùng thiết bị trong Zone.");
            var recommendations = new List<OnlineReportDeviceRecommendation>();
            foreach (var item in items)
            {
                var id = item.PublicContentId!.Value;
                oldItems.TryGetValue(id, out var old);
                var supplied = catalog.GetValueOrDefault(id);
                if (supplied is null && (old is null || item.Quantity > old.Quantity))
                    throw new ConflictException("Thiết bị không còn đủ điều kiện cung cấp.");
                recommendations.Add((old ?? supplied!) with { Quantity = item.Quantity });
            }
            var rate = recommendations.Sum(item => (item.MonthlyRentVnd ?? 0) * item.Quantity);
            var cropFlex = oldZone.CropFlex?.PackageCode == zone.CropFlex?.PackageCode ? oldZone.CropFlex :
                zone.CropFlex is not { } choice ? null : choice.PackageCode == "NONE" ? new("NONE") :
                    new ZoneCropFlexChoice(choice.PackageCode, previewPolicy!.Id, previewPolicy.VersionCode,
                        choice.PackageCode switch { "BASIC" => previewPolicy.Packages.Basic,
                            "STANDARD" => previewPolicy.Packages.Standard, _ => previewPolicy.Packages.Premium });
            zones.Add(source.Zones[index] with { DeviceRecommendations = recommendations.ToArray(), RentalMonths = zone.RentalMonths,
                CropFlex = cropFlex, CropFlexSnapshot = null, MonthlyRentalTotalVnd = rate,
                EstimatedRentalTotalVnd = zone.RentalMonths is { } months ? rate * months : null });
        }

        var previousCounts = (from zone in previous.Zones from item in zone.DeviceRecommendations ?? []
                             where item.InventoryDeviceTypeId != null group item by item.InventoryDeviceTypeId!.Value)
                             .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var increases = (from zone in zones from item in zone.DeviceRecommendations ?? []
                        where item.InventoryDeviceTypeId != null group item by item.InventoryDeviceTypeId!.Value)
                        .Where(g => g.Sum(x => x.Quantity) > previousCounts.GetValueOrDefault(g.Key)).ToArray();
        if (increases.Length > 0)
        {
            var typeIds = increases.Select(g => g.Key).ToArray();
            var stock = await RentalStock.Balances(db).Where(x => typeIds.Contains(x.TypeId))
                .ToDictionaryAsync(x => x.TypeId, ct);
            foreach (var group in increases)
            {
                var quantity = group.Sum(x => x.Quantity);
                var available = stock.GetValueOrDefault(group.Key)?.Available ?? 0;
                var product = group.First();
                if (quantity > available)
                    throw RentalStock.Shortage(product.ProductName ?? "Thiết bị", product.Sku, quantity, available);
            }
        }
        var result = source with { Zones = zones.ToArray(), DevicePoints = draft.DevicePoints ?? previous.DevicePoints, DraftStep = draft.DraftStep,
            DraftSavedAt = draft.DraftSavedAt, DraftEditor = null, RentalPricesConfirmed = false };
        if (!confirmCurrentPrices) return result;
        if (result.Zones.Length == 0 || result.Zones.Any(zone => zone.DeviceRecommendations is not { Length: > 0 }))
            throw new FluentValidation.ValidationException("Mỗi Zone cần có ít nhất một thiết bị thuê.");

        var confirmation = result with { Zones = result.Zones.Select((zone, index) => zone with {
            CropFlex = draft.Zones[index].CropFlex,
            DeviceRecommendations = (zone.DeviceRecommendations ?? []).Select(item => {
                var acknowledged = draft.Zones[index].DeviceRecommendations!.Single(x => x.PublicContentId == item.PublicContentId);
                if (!acknowledged.PriceRevision.HasValue)
                    throw new ConflictException("Xác nhận phiên bản giá thuê hiện hành cho tất cả thiết bị.");
                return item with { MonthlyRentVnd = acknowledged.MonthlyRentVnd, PriceRevision = acknowledged.PriceRevision };
            }).ToArray()
        }).ToArray() };
        confirmation = await CaptureZoneRentalPlansAsync(confirmation, ct);
        var checkedCropFlex = await CaptureCropFlexAsync(confirmation, ct);
        return confirmation with { RentalPricesConfirmed = true, Zones = confirmation.Zones.Select((zone, index) =>
            zone with { CropFlexSnapshot = checkedCropFlex.Zones[index].CropFlexSnapshot }).ToArray() };
    }
}

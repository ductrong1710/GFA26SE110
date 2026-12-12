using System.Globalization;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using static FarmMonitoring.Infrastructure.ElectronicRentalPdf;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    private static (string Content, byte[] Pdf) RenderAgreement(ElectronicRental rental, Snapshot snapshot,
        RentalTermsVersion terms, RentalTermsContent.AgreementTerms clauses, TenantInput tenant, int version, int? rateBps, bool demonstration)
    {
        var company = new List<string> { terms.Company, $"Địa chỉ: {terms.Address}", $"Đại diện: {terms.Representative}", $"Liên hệ: {terms.Contact}" };
        if (RentalDocumentSettings.TaxIdForDisplay(terms.TaxId, demonstration) is { } taxId)
            company.Add($"Mã số thuế: {taxId}");
        var scope = new List<string>
        {
            $"Trang trại: {snapshot.FarmName}",
            $"Địa điểm thuê: {snapshot.Address}",
            "Kỳ thuê bắt đầu khi hoàn tất nghiệm thu, thanh toán và kích hoạt theo hợp đồng."
        };
        if (snapshot.Latitude is double latitude && snapshot.Longitude is double longitude)
            scope.Add(FormattableString.Invariant($"Tọa độ khảo sát: {latitude}, {longitude}"));
        if (snapshot.FarmEquipment is { } shared)
            scope.Add($"Thiết bị dùng chung của trang trại: {shared.RentalMonths} tháng.");
        foreach (var zone in snapshot.Zones)
        {
            var surveyed = snapshot.SurveyZones.FirstOrDefault(item => item.Key == zone.SourceZoneKey);
            scope.Add($"{zone.Name}: {zone.RentalMonths} tháng | Cây trồng: {surveyed?.Crop ?? "Chưa ghi nhận"} | Diện tích: {Area(surveyed)}");
        }

        var sections = new List<Section>
        {
            new("BÊN A · BÊN CHO THUÊ", string.Join('\n', company)),
            new("BÊN B · BÊN THUÊ", $"{tenant.Name}\nSố giấy tờ định danh: {tenant.IdentityNumber}\nĐịa chỉ: {tenant.Address}\nLiên hệ: {tenant.Phone} | {tenant.Email}"),
            new("PHẠM VI VÀ THỜI HẠN THUÊ", string.Join('\n', scope)),
            new("ĐIỀU KHOẢN HỢP ĐỒNG", clauses.Introduction)
        };
        sections.AddRange(clauses.Articles.Select(article => new Section(article.Title,
            rental.CropFlexVnd > 0 && terms.NonPaymentForfeiture
                ? article.Body.Replace(RentalNonPaymentClause, NonPaymentClause, StringComparison.Ordinal)
                : article.Body)));
        var tables = new List<Table>();
        if (snapshot.FarmEquipment is { } farm)
            tables.Add(EquipmentTable("Thiết bị dùng chung của trang trại", farm.RentalMonths, farm.Devices, farm.RentalTotalVnd));
        foreach (var zone in snapshot.Zones)
            tables.Add(EquipmentTable(zone.Name, zone.RentalMonths ?? throw new ConflictException("Thiếu thời hạn thuê của khu vực."),
                zone.Devices, zone.RentalTotalVnd));
        tables.Add(PaymentSchedule(rental, rateBps));

        var confirmation = new Section("XÁC NHẬN HỢP ĐỒNG ĐIỆN TỬ",
            "Bên B xác nhận bản hợp đồng này trên SmartFarm. Chứng từ xác nhận điện tử được lưu riêng và ghi nhận người xác nhận, thời điểm, phiên bản tài liệu cùng mã kiểm tra tính toàn vẹn của bản hợp đồng đã phát hành.");
        var content = string.Join("\n\n", sections.Select(section => section.Heading + "\n" + section.Body));
        if (demonstration) content = DemonstrationNotice + "\n\n" + content;
        var pdf = GenerateAgreement($"HĐ-{rental.Id}", version, terms.Id, demonstration, sections, tables, confirmation);
        return (content, pdf);
    }

    private static Table EquipmentTable(string name, int months, IReadOnlyList<ApprovedRentalDevice> devices, decimal subtotal) =>
        new(name, ["Thiết bị", "Mã hàng", "SL", "Đơn giá/tháng", "Thời hạn", "Thành tiền"],
            [145, 76, 30, 85, 68, 99],
            devices.Select(device => new[]
            {
                device.Snapshot.ProductName ?? "Thiết bị", device.Snapshot.Sku ?? "—",
                device.Snapshot.Quantity.ToString(CultureInfo.InvariantCulture), Money(device.Snapshot.MonthlyRentVnd ?? 0),
                $"{months} tháng", Money(device.TermTotalVnd)
            }).Concat([["Cộng tiền thuê", "", "", "", "", Money(subtotal)]]).ToArray());

    private static Table PaymentSchedule(ElectronicRental rental, int? rateBps)
    {
        var rate = rateBps is int value
            ? " (" + (value / 100m).ToString("0.##", CultureInfo.GetCultureInfo("vi-VN")) + "%)" : "";
        var rows = new List<string[]> { new[] { rental.CropFlexVnd > 0 ? "Tổng tiền thuê" : "Tổng giá trị hợp đồng", Money(rental.RentalVnd) } };
        if (rental.CropFlexVnd > 0)
        {
            rows.Add(["Phí CropFlex đã phát sinh theo phương án đã thanh toán", Money(rental.CropFlexVnd)]);
            rows.Add(["Tổng giá trị hợp đồng", Money(rental.RentalVnd + rental.CropFlexVnd)]);
        }
        rows.Add(["Đợt 1 - Tiền đặt cọc" + rate, Money(rental.DepositVnd)]);
        if (rental.CropFlexVnd > 0)
            rows.Add(["Tổng thanh toán đợt 1", Money(rental.DepositVnd + rental.CropFlexVnd)]);
        rows.Add(["Đợt 2 - Thanh toán phần còn lại sau nghiệm thu", Money(rental.BalanceVnd)]);
        return new("Tiến độ thanh toán", ["Khoản thanh toán", "Số tiền"], [354, 149], rows.ToArray(),
            KeepTogether: true, Note: "Số tiền được chốt theo phương án thuê của hợp đồng này.");
    }
}

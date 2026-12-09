using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static FarmMonitoring.Application.Interfaces.InventoryWorkbookLayout;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InventoryRepository
{
    public async Task<InventoryWorkbookPreview> PreviewWorkbookAsync(InventoryWorkbookInput workbook, CancellationToken ct)
    {
        var records = await LoadWorkbookRecordsAsync(workbook, false, ct);
        return ValidateWorkbook(workbook, records);
    }

    public async Task<InventoryWorkbookResult> ImportWorkbookAsync(InventoryWorkbookInput workbook, int actorId,
        string sourceFile, string workbookHash, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await InventorySerialAllocator.LockImportsAsync(db, ct);
        await LockFirmwareCatalogAsync(ct);
        var existingReceipts = await db.Set<StockImport>().AsNoTracking().Where(x => x.WorkbookHash == workbookHash)
            .OrderBy(x => x.Id).Select(x => new WorkbookReceiptResult(x.Id, x.Code!, x.Devices.Count)).ToArrayAsync(ct);
        if (existingReceipts.Length > 0) return new(existingReceipts, true);

        var records = await LoadWorkbookRecordsAsync(workbook, true, ct);
        var preview = ValidateWorkbook(workbook, records);
        if (preview.Issues.FirstOrDefault() is { } first)
            throw new ValidationException($"{first.Sheet}, dòng {first.Row}, {first.Column}: {first.Message}");

        foreach (var row in workbook.Categories)
        {
            if (records.Categories.ContainsKey(row.Code)) continue;
            var category = new InventoryCategory { Code = row.Code, Name = row.Name };
            records.Categories.Add(row.Code, category);
            db.Add(category);
        }
        foreach (var row in workbook.Products)
        {
            var category = records.Categories[row.CategoryCode];
            if (records.Products.TryGetValue(row.Sku, out var product))
            {
                if (product.CategoryId is null) product.Category = category;
                continue;
            }
            var photo = EvidenceImages.Decode([row.Image!]).Single();
            var created = new InventoryDeviceType
            {
                Sku = row.Sku, Title = row.Title, Category = category, Description = row.Description,
                DeploymentRole = row.DeploymentRole, DriverCode = row.DriverCode, SensorBoardCode = row.BoardProfile,
                FirmwareDriverId = row.FirmwareDriverId,
                MeasurementsJson = JsonSerializer.Serialize(MeasurementsFor(row)),
                TechnicalSpecifications = NormalizeSpecifications(row.TechnicalSpecifications),
                Image = photo.Content, ImageType = photo.ContentType
            };
            records.Products.Add(row.Sku, created);
            db.Add(created);
        }

        var now = clock.GetUtcNow();
        var receipts = workbook.Serials.GroupBy(x => x.ReceiptCode).Select(group =>
            new StockImport { Code = group.Key, WorkbookHash = workbookHash, ActorId = actorId, CreatedAt = now, SourceFile = sourceFile })
            .ToDictionary(x => x.Code!);
        try
        {
            await db.SaveChangesAsync(ct);
            db.AddRange(receipts.Values);
            foreach (var row in workbook.Serials)
                AddReceivedDevice(receipts[row.ReceiptCode], records.Products[row.Sku].Id, row.Serial, row.ImportDate!.Value,
                    row.PurchasePrice, row.BatchCode, row.Supplier, row.Note);
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
               { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_inventory_type_sku" or "ux_inventory_device_code" or "ux_inventory_category_code" or "ux_stock_import_code" })
        {
            throw new ConflictException("Dữ liệu nhập kho vừa thay đổi. Hãy kiểm tra lại tệp trước khi xác nhận.");
        }
        var typeIds = workbook.Serials.Select(row => records.Products[row.Sku].Id).Distinct().ToArray();
        await InventorySerialAllocator.ObserveLegacyAsync(db, workbook.Serials.Select(row => row.Serial).ToArray(), ct);
        await RentalStock.GrantInstallationSupplementsAsync(db, typeIds, now, ct);
        await transaction.CommitAsync(ct);
        return new(receipts.Values.Select(x => new WorkbookReceiptResult(x.Id, x.Code!, x.Devices.Count)).ToArray(), false);
    }

    private sealed record WorkbookRecords(Dictionary<string, InventoryCategory> Categories,
        Dictionary<string, InventoryDeviceType> Products, HashSet<string> Serials, HashSet<string> Receipts,
        Dictionary<int, string> FirmwareStatuses);

    private async Task<WorkbookRecords> LoadWorkbookRecordsAsync(InventoryWorkbookInput input, bool write, CancellationToken ct)
    {
        var categories = input.Categories.Select(x => x.Code).Concat(input.Products.Select(x => x.CategoryCode)).Distinct().ToArray();
        var skus = input.Products.Select(x => x.Sku).Concat(input.Serials.Select(x => x.Sku)).Distinct().ToArray();
        var serials = input.Serials.Select(x => x.Serial).Distinct().ToArray();
        var receipts = input.Serials.Select(x => x.ReceiptCode).Distinct().ToArray();
        var products = db.Set<InventoryDeviceType>().Where(x => x.Sku != null && skus.Contains(x.Sku));
        if (write)
        {
            var ids = await products.Select(x => x.Id).ToArrayAsync(ct);
            await RentalStock.LockTypesAsync(db, ids, ct);
        }
        return new(await db.Set<InventoryCategory>().Where(x => categories.Contains(x.Code)).ToDictionaryAsync(x => x.Code, ct),
            await products.Include(x => x.Category).ToDictionaryAsync(x => x.Sku!, ct),
            (await db.Set<InventoryDevice>().Where(x => serials.Contains(x.DeviceCode)).Select(x => x.DeviceCode).ToArrayAsync(ct)).ToHashSet(),
            (await db.Set<StockImport>().Where(x => x.Code != null && receipts.Contains(x.Code)).Select(x => x.Code!).ToArrayAsync(ct)).ToHashSet(),
            await db.SensorDriverDefinitions.Where(x => input.Products.Select(p => p.FirmwareDriverId).Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Status, ct));
    }

    private InventoryWorkbookPreview ValidateWorkbook(InventoryWorkbookInput input, WorkbookRecords records)
    {
        var issues = input.Issues.ToList();
        var repeatedCategories = Duplicates(input.Categories.Select(x => x.Code));
        var repeatedProducts = Duplicates(input.Products.Select(x => x.Sku));
        var repeatedSerials = Duplicates(input.Serials.Select(x => x.Serial));
        var suppliedCategories = input.Categories.Select(x => x.Code).ToHashSet();
        var suppliedProducts = input.Products.Select(x => x.Sku).ToHashSet();
        var mixedDates = input.Serials.GroupBy(x => x.ReceiptCode).Where(g => g.Select(row => row.ImportDate).Distinct().Count() != 1)
            .Select(g => g.Key).ToHashSet();
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);

        foreach (var row in input.Categories)
        {
            if (!ValidCode(row.Code)) issues.Add(new(Categories, row.Row, "Mã danh mục", "Nhập mã tối đa 64 ký tự."));
            else if (repeatedCategories.Contains(row.Code)) issues.Add(new(Categories, row.Row, "Mã danh mục", "Mã danh mục bị trùng."));
            if (row.Name.Length is 0 or > 200) issues.Add(new(Categories, row.Row, "Tên danh mục", "Nhập tên tối đa 200 ký tự."));
            else if (records.Categories.TryGetValue(row.Code, out var existing) && row.Name != existing.Name)
                issues.Add(new(Categories, row.Row, "Tên danh mục", "Tên khác dữ liệu kho hiện tại."));
        }
        foreach (var row in input.Products)
        {
            records.Products.TryGetValue(row.Sku, out var current);
            if (!ValidCode(row.Sku)) issues.Add(new(Products, row.Row, "SKU", "Nhập SKU tối đa 64 ký tự."));
            else if (repeatedProducts.Contains(row.Sku)) issues.Add(new(Products, row.Row, "SKU", "SKU bị trùng trong sheet."));
            if (!ValidCode(row.CategoryCode) || !suppliedCategories.Contains(row.CategoryCode) && !records.Categories.ContainsKey(row.CategoryCode))
                issues.Add(new(Products, row.Row, "Mã danh mục", "Danh mục chưa tồn tại trong kho hoặc trong sheet Danh_Muc."));
            else if (current?.Category is { } category && category.Code != row.CategoryCode)
                issues.Add(new(Products, row.Row, "Mã danh mục", "SKU đã thuộc danh mục khác."));
            ValidateWorkbookProduct(row, current, issues);
            if (row.FirmwareDriverId is int firmware)
            {
                if (row.DeploymentRole != "SENSOR" || firmware <= 0 ||
                    current is not null && firmware != current.FirmwareDriverId ||
                    !records.FirmwareStatuses.TryGetValue(firmware, out var status) || current is null && status != "ACTIVE")
                    issues.Add(new(Products, row.Row, "FirmwareDriverId", "Chọn driver firmware ACTIVE cho SKU SENSOR mới; SKU đã có phải giữ binding hiện hành."));
            }
        }
        if (input.Serials.Length == 0)
            issues.Add(new(Serials, 2, "Serial", "Nhập ít nhất một thiết bị vật lý."));
        foreach (var row in input.Serials)
        {
            if (!ValidCode(row.ReceiptCode)) issues.Add(new(Serials, row.Row, "Mã phiếu nhập", "Nhập mã phiếu tối đa 64 ký tự."));
            else if (records.Receipts.Contains(row.ReceiptCode)) issues.Add(new(Serials, row.Row, "Mã phiếu nhập", "Mã phiếu đã có trong kho."));
            if (row.ImportDate is null || row.ImportDate > today || mixedDates.Contains(row.ReceiptCode))
                issues.Add(new(Serials, row.Row, "Ngày nhập", "Dùng yyyy-MM-dd, không vượt ngày hiện tại và thống nhất trong cùng phiếu."));
            if (!ValidCode(row.Sku) || !suppliedProducts.Contains(row.Sku) && !records.Products.ContainsKey(row.Sku) ||
                records.Products.TryGetValue(row.Sku, out var product) && !product.Active)
                issues.Add(new(Serials, row.Row, "SKU", "SKU phải đang hoạt động trong kho hoặc có trong sheet San_Pham."));
            if (!ValidCode(row.Serial, 120) || row.Serial != row.Serial.Trim())
                issues.Add(new(Serials, row.Row, "Serial", "Nhập serial tối đa 120 ký tự và không có khoảng trắng ở hai đầu."));
            else if (repeatedSerials.Contains(row.Serial) || records.Serials.Contains(row.Serial))
                issues.Add(new(Serials, row.Row, "Serial", records.Serials.Contains(row.Serial) ? "Serial đã có trong kho." : "Serial bị trùng trong workbook."));
            if (row.PurchasePrice is decimal price && (price is < 0 or > 999999999999999999m || price != decimal.Truncate(price)))
                issues.Add(new(Serials, row.Row, "Giá nhập", "Giá nhập phải là số nguyên VND không âm, tối đa 18 chữ số."));
            if (row.BatchCode?.Length > 120) issues.Add(new(Serials, row.Row, "Lô hàng", "Tối đa 120 ký tự."));
            if (row.Supplier?.Length > 200) issues.Add(new(Serials, row.Row, "Nhà cung cấp", "Tối đa 200 ký tự."));
            if (row.Note?.Length > 1000) issues.Add(new(Serials, row.Row, "Ghi chú", "Tối đa 1.000 ký tự."));
        }

        var invalidProducts = issues.Where(x => x.Sheet == Products).Select(x => x.Row).ToHashSet();
        var invalidCategories = issues.Where(x => x.Sheet == Categories).Select(x => x.Row).ToHashSet();
        var badCategories = input.Categories.Where(x => invalidCategories.Contains(x.Row)).Select(x => x.Code).ToHashSet();
        var badSkus = input.Products.Where(x => invalidProducts.Contains(x.Row) || badCategories.Contains(x.CategoryCode)).Select(x => x.Sku).ToHashSet();
        foreach (var row in input.Serials.Where(x => badSkus.Contains(x.Sku)))
            issues.Add(new(Serials, row.Row, "SKU", "Dòng SKU hoặc danh mục liên quan có lỗi."));
        var invalidSerials = issues.Where(x => x.Sheet == Serials).Select(x => x.Row).ToHashSet();
        var valid = input.Serials.Where(x => !invalidSerials.Contains(x.Row)).ToArray();
        return new(input.Categories.Select(x => new WorkbookCategoryPreview(x.Row, x.Code, x.Name, records.Categories.ContainsKey(x.Code))).ToArray(),
            input.Products.Select(x => new WorkbookProductPreview(x.Row, x.Sku, x.CategoryCode, x.Title, records.Products.ContainsKey(x.Sku),
                x.DeploymentRole, x.DriverCode, x.BoardProfile, MeasurementsFor(x), x.Image, x.Description, x.TechnicalSpecifications,
                x.FirmwareDriverId ?? records.Products.GetValueOrDefault(x.Sku)?.FirmwareDriverId)).ToArray(),
            input.Serials.Select(x => new WorkbookSerialPreview(x.Row, x.ReceiptCode, x.ImportDate, x.Sku, x.Serial, x.PurchasePrice,
                records.Serials.Contains(x.Serial), x.BatchCode, x.Supplier, x.Note)).ToArray(),
            issues.OrderBy(x => x.Sheet).ThenBy(x => x.Row).ToArray(), input.Serials.Length, valid.Length, valid.Sum(x => x.PurchasePrice ?? 0));
    }

    private static void ValidateWorkbookProduct(WorkbookProduct row, InventoryDeviceType? current, List<WorkbookIssue> issues)
    {
        void Issue(string column, string message) => issues.Add(new(Products, row.Row, column, message));
        if (row.Title.Length is 0 or > 200 || current is not null && row.Title != current.Title)
            Issue("Tên sản phẩm", "Tên bắt buộc, tối đa 200 ký tự và phải khớp SKU đã có.");
        if (row.DeploymentRole is not ("SENSOR" or "SENSOR_GATEWAY" or "UAV" or "UAV_GATEWAY" or "OTHER") ||
            current is not null && (current.DeploymentRole ?? "OTHER") != row.DeploymentRole)
            Issue("Loại thiết bị", "Loại thiết bị không hợp lệ hoặc khác SKU hiện tại.");
        if (row.DeploymentRole == "SENSOR" ? InstallationHardwareCatalog.Driver(row.DriverCode) is null : row.DriverCode is not null)
            Issue("DriverCode", "Cảm biến cần driver trong catalog. Các loại khác để trống.");
        if (row.DeploymentRole == "SENSOR_GATEWAY" ? InstallationHardwareCatalog.Board(row.BoardProfile) is null : row.BoardProfile is not null)
            Issue("BoardProfile", "Sensor Gateway cần profile board trong catalog. Các loại khác để trống.");
        if (current is not null && InstallationHardwareCatalog.CanonicalDriverCode(current.DriverCode) != row.DriverCode)
            Issue("DriverCode", "Driver khác SKU hiện tại.");
        if (current is not null && current.SensorBoardCode != row.BoardProfile) Issue("BoardProfile", "Profile board khác SKU hiện tại.");
        if (row.Measurements is { } raw && !NormalizeMeasurements(raw).SequenceEqual(MeasurementsFor(row), StringComparer.OrdinalIgnoreCase))
            Issue("Chức năng đo", "Chức năng đo cảm biến phải khớp driver.");
        if (row.Measurements is { } measurements && (measurements.Length > 30 || measurements.Any(x => x.Trim().Length > 150)))
            Issue("Chức năng đo", "Tối đa 30 chức năng đo, mỗi mục tối đa 150 ký tự.");
        if (current is not null && row.Measurements is not null &&
            !NormalizeMeasurements(JsonSerializer.Deserialize<string[]>(current.MeasurementsJson ?? "[]"))
                .SequenceEqual(MeasurementsFor(row), StringComparer.OrdinalIgnoreCase))
            Issue("Chức năng đo", "Chức năng đo khác SKU hiện tại.");
        if (row.Description?.Length > 2000 || row.Description is not null && current is not null && row.Description != current.Description)
            Issue("Mô tả", "Mô tả tối đa 2.000 ký tự và phải khớp SKU đã có.");
        if (row.TechnicalSpecifications?.Length > 2000 || row.TechnicalSpecifications is not null && current is not null &&
            NormalizeSpecifications(row.TechnicalSpecifications) != current.TechnicalSpecifications)
            Issue("Thông số kỹ thuật", "Thông số tối đa 2.000 ký tự và phải khớp SKU đã có.");
        if (row.Image is null)
        {
            if (current is null) Issue("Hình ảnh", "SKU mới cần một ảnh đại diện PNG hoặc JPEG.");
            return;
        }
        try
        {
            var image = EvidenceImages.Decode([row.Image]).Single();
            if (current is not null && (current.ImageType != image.ContentType || current.Image is null || !current.Image.AsSpan().SequenceEqual(image.Content)))
                Issue("Hình ảnh", "Ảnh khác SKU hiện tại. Để trống ô này khi nhập thêm.");
        }
        catch (ValidationException error) { Issue("Hình ảnh", error.Message); }
    }

    private static string[] MeasurementsFor(WorkbookProduct row) =>
        NormalizeMeasurements(InstallationHardwareCatalog.Driver(row.DriverCode)?.Measurements.ToArray() ??
            (row.DeploymentRole == "OTHER" ? row.Measurements : null));

    private static HashSet<string> Duplicates(IEnumerable<string> values) =>
        values.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet();

    private static bool ValidCode(string value, int length = 64) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= length && !value.Any(char.IsControl);
}

using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.PublicInformation;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text.Json;
using System.Security.Cryptography;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InventoryRepository(AppDbContext db, TimeProvider clock) : IInventoryRepository
{
    public Task<StockProduct[]> ProductsAsync(bool rentableOnly, CancellationToken ct)
    {
        var balances = RentalStock.Balances(db);
        var types = db.Set<InventoryDeviceType>().AsNoTracking();
        var products = db.PublicContent.AsNoTracking().Where(x => x.Kind == PublicContentKind.DEVICE);
        if (rentableOnly)
            return (from product in products
                join type in types on product.InventoryDeviceTypeId equals (int?)type.Id
                join balance in balances on type.Id equals balance.TypeId
                where product.Published && product.Available && product.AllowRental && product.EstimatedMonthlyRentVnd > 0 && type.Active
                    && balance.Available > 0
                orderby type.Title, product.Id
                select new StockProduct(product.Id, type.Sku, type.Title, product.Model, product.EstimatedMonthlyRentVnd,
                    type.MeasurementsJson, product.Revision, 0,
                    balance.Available,
                    0, 0, type.ImageType != null, null, product.Id, null, type.TechnicalSpecifications, type.Id, 0, type.DeploymentRole,
                    type.DriverCode, type.SensorBoardCode)).ToArrayAsync(ct);
        return StockProducts(types.Where(type => type.Active)).ToArrayAsync(ct);
    }

    public Task<StockProduct[]> PublicationCandidatesAsync(CancellationToken ct) =>
        StockProducts(db.Set<InventoryDeviceType>().AsNoTracking().Where(type => type.Active && type.Sku != null
            && !db.PublicContent.Any(post => post.InventoryDeviceTypeId == type.Id)
            && db.Set<InventoryDevice>().Any(device => device.ProductId == type.Id && device.Status == InventoryDeviceStatus.Available)))
            .ToArrayAsync(ct);

    private IQueryable<StockProduct> StockProducts(IQueryable<InventoryDeviceType> types)
    {
        var devices = db.Set<InventoryDevice>();
        var products = db.PublicContent.AsNoTracking().Where(x => x.Kind == PublicContentKind.DEVICE);
        return from x in types
               join balance in RentalStock.Balances(db) on x.Id equals balance.TypeId
               orderby x.Title, x.Id
               select new StockProduct(x.Id, x.Sku, x.Title,
            null, products.Where(p => p.InventoryDeviceTypeId == x.Id).Select(p => p.EstimatedMonthlyRentVnd).FirstOrDefault(),
            x.MeasurementsJson, products.Where(p => p.InventoryDeviceTypeId == x.Id).Select(p => p.Revision).FirstOrDefault(),
            devices.Count(d => d.ProductId == x.Id),
            balance.Available,
            devices.Count(d => d.ProductId == x.Id && (d.Status == InventoryDeviceStatus.Damaged || d.Status == InventoryDeviceStatus.WaitingRepair)),
            devices.Count(d => d.ProductId == x.Id && d.Status == InventoryDeviceStatus.Retired), x.ImageType != null,
            devices.Where(d => d.ProductId == x.Id).Sum(d => d.PurchasePrice),
            products.Where(p => p.InventoryDeviceTypeId == x.Id).Select(p => (int?)p.Id).FirstOrDefault(),
            products.Where(p => p.InventoryDeviceTypeId == x.Id).Select(p => (bool?)p.Published).FirstOrDefault(), x.TechnicalSpecifications,
            null, balance.Held, x.DeploymentRole, x.DriverCode, x.SensorBoardCode, x.FirmwareDriverId,
            x.FirmwareDriver == null ? null : new InventoryFirmwareDriver(x.FirmwareDriver.Id,
                x.FirmwareDriver.DriverCode, x.FirmwareDriver.DriverVersion, x.FirmwareDriver.Release.BoardType,
                x.FirmwareDriver.Release.FirmwareVersion, x.FirmwareDriver.DisplayName,
                x.FirmwareDriver.InterfaceType, x.FirmwareDriver.Status),
            devices.Count(d => d.ProductId == x.Id && d.Status == InventoryDeviceStatus.Available),
            devices.Count(d => d.ProductId == x.Id && d.Status == InventoryDeviceStatus.Issued),
            devices.Count(d => d.ProductId == x.Id && d.Status == InventoryDeviceStatus.WaitingRepair), x.CategoryId,
            products.Where(p => p.InventoryDeviceTypeId == x.Id).Select(p => p.Body).FirstOrDefault());
    }

    public async Task<PagedResult<InventoryDevice>> DevicesAsync(int productId, string? search, InventoryDeviceStatus? status,
        string? batch, DateOnly? date, PageQuery page, CancellationToken ct, string? batchKey = null, bool unbatched = false)
    {
        var query = db.Set<InventoryDevice>().AsNoTracking().Where(x => x.ProductId == productId);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.DeviceCode.Contains(search));
        if (status.HasValue) query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(batch)) query = query.Where(x => x.BatchCode == batch);
        if (unbatched) query = query.Where(x => EF.Property<string?>(x, "BatchKey") == null);
        else if (!string.IsNullOrWhiteSpace(batchKey))
        {
            var key = await InventorySerialAllocator.CanonicalBatchAsync(db, batchKey, ct);
            query = query.Where(x => EF.Property<string>(x, "BatchKey") == key);
        }
        if (date.HasValue) query = query.Where(x => x.ImportDate == date);
        var count = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize).ToArrayAsync(ct);
        return new(items, count, page.Page, page.PageSize);
    }

    public Task<StockCategory[]> CategoriesAsync(CancellationToken ct) =>
        db.Set<InventoryCategory>().AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new StockCategory(x.Id, x.Code, x.Name,
                db.Set<InventoryDeviceType>().Count(type => type.Active && type.CategoryId == x.Id))).ToArrayAsync(ct);

    public async Task<StockCategory> SaveCategoryAsync(int? id, SaveCategoryRequest request, CancellationToken ct)
    {
        var code = InventoryCategoryRules.Code(request.Code);
        var name = InventoryCategoryRules.Name(request.Name);
        if (!InventoryCategoryRules.ValidName(name))
            throw new ValidationException("Nhập tên danh mục từ 1 đến 200 ký tự.");
        var categories = db.Set<InventoryCategory>();
        InventoryCategory category;
        if (id.HasValue)
        {
            category = await categories.FindAsync([id.Value], ct)
                ?? throw new NotFoundException("Không tìm thấy danh mục thiết bị.");
            if (request.Code is not null && code != category.Code)
                throw new ValidationException("Không thể thay đổi mã danh mục.");
        }
        else
        {
            if (!ValidCode(code)) throw new ValidationException("Nhập mã danh mục từ 1 đến 64 ký tự.");
            category = new InventoryCategory { Code = code };
            categories.Add(category);
        }
        category.Name = name;
        var skuCount = id.HasValue ? await db.Set<InventoryDeviceType>().CountAsync(x => x.Active && x.CategoryId == id, ct) : 0;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_inventory_category_code" })
        {
            throw new ConflictException("Mã danh mục đã tồn tại. Vui lòng chọn mã khác.");
        }
        return new StockCategory(category.Id, category.Code, category.Name, skuCount);
    }

    public async Task<PagedResult<StockBatch>> BatchesAsync(int? productId, PageQuery page, CancellationToken ct)
    {
        var devices = db.Set<InventoryDevice>().AsNoTracking();
        if (productId.HasValue) devices = devices.Where(d => d.ProductId == productId);
        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            var term = await InventorySerialAllocator.CanonicalBatchAsync(db, page.Search, ct);
            devices = devices.Where(d => EF.Property<string>(d, "BatchKey").Contains(term));
        }
        var groups = from d in devices
                     join t in db.Set<InventoryDeviceType>() on d.ProductId equals t.Id
                     group d by new { d.ProductId, t.Sku, Key = EF.Property<string?>(d, "BatchKey") };
        var count = await groups.Select(g => g.Key).CountAsync(ct);
        var rows = await groups.OrderBy(g => g.Key.ProductId).ThenBy(g => g.Key.Key)
            .Select(g => new StockBatch(g.Key.ProductId, g.Key.Sku, g.Key.Key, g.Count(),
                g.Select(d => d.StockImportId).Distinct().Count(), g.Min(d => d.ImportDate), g.Max(d => d.ImportDate),
                g.Count(d => d.Status == InventoryDeviceStatus.Available), g.Count(d => d.Status == InventoryDeviceStatus.Issued),
                g.Count(d => d.Status == InventoryDeviceStatus.Damaged), g.Count(d => d.Status == InventoryDeviceStatus.WaitingRepair),
                g.Count(d => d.Status == InventoryDeviceStatus.Retired)))
            .Skip((page.Page - 1) * page.PageSize).Take(page.PageSize).ToArrayAsync(ct);
        return new(rows, count, page.Page, page.PageSize);
    }

    public Task<PublicImage?> ProductImageAsync(int id, CancellationToken ct, bool publicProduct = false)
    {
        var types = db.Set<InventoryDeviceType>().AsNoTracking();
        if (!publicProduct)
            return types.Where(x => x.Id == id && x.ImageType != null)
                .Select(x => new PublicImage(x.ImageType!, x.Image!)).SingleOrDefaultAsync(ct);
        return (from product in db.PublicContent.AsNoTracking()
            join type in types on product.InventoryDeviceTypeId equals (int?)type.Id
            where product.Id == id && product.Published && product.AllowRental && product.Available && type.Active
                && type.ImageType != null
            select new PublicImage(type.ImageType!, type.Image!)).SingleOrDefaultAsync(ct);
    }

    private async Task<InventoryDeviceType> LockHiddenTypeAsync(int id, CancellationToken ct)
    {
        await RentalStock.LockTypesAsync(db, [id], ct);
        var type = await db.Set<InventoryDeviceType>().SingleOrDefaultAsync(x => x.Id == id && x.Active, ct)
            ?? throw new NotFoundException("Không tìm thấy loại thiết bị trong kho.");
        if (await db.PublicContent.AnyAsync(x => x.InventoryDeviceTypeId == id && x.Published, ct))
            throw new ConflictException("Thiết bị đang công khai. Hãy tắt Công khai trước khi chỉnh sửa hoặc xóa.");
        return type;
    }

    public async Task DeleteTypeAsync(int id, int actorId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var type = await LockHiddenTypeAsync(id, ct);
        var balance = await RentalStock.Balances(db).SingleAsync(x => x.TypeId == id, ct);
        var devices = db.Set<InventoryDevice>().Where(x => x.ProductId == id);
        var claimed = RentalStock.ClaimedDeviceIds(db);
        if (balance.Held > 0 || await devices.AnyAsync(x => x.Status == InventoryDeviceStatus.Issued ||
            x.Status == InventoryDeviceStatus.WaitingRepair || claimed.Contains(x.Id), ct))
            throw new ConflictException("Không thể xóa SKU có thiết bị đang giữ, đã xuất hoặc đang chờ sửa.");

        type.Active = false;
        var now = clock.GetUtcNow();
        foreach (var device in await devices.Where(x => x.Status != InventoryDeviceStatus.Retired).ToListAsync(ct))
        {
            db.Add(new StockMovement { Device = device, ActorId = actorId, CreatedAt = now,
                PreviousStatus = device.Status, Status = InventoryDeviceStatus.Retired, Reason = "Xóa SKU khỏi kho" });
            device.Status = InventoryDeviceStatus.Retired;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task UpdateDeviceAsync(int id, UpdateInventoryDeviceRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var typeId = await db.Set<InventoryDevice>().Where(x => x.Id == id).Select(x => (int?)x.ProductId)
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy thiết bị kho.");
        await LockHiddenTypeAsync(typeId, ct);
        var device = await db.Set<InventoryDevice>().SingleAsync(x => x.Id == id, ct);
        if (device.Status is InventoryDeviceStatus.Issued or InventoryDeviceStatus.Retired ||
            await RentalStock.ClaimedDeviceIds(db).ContainsAsync(id, ct))
            throw new ConflictException("Thiết bị đang được giữ, đã xuất hoặc đã ngừng sử dụng.");
        if (request.Supplier?.Length > 200 || request.Note?.Length > 1000)
            throw new ValidationException("Nhà cung cấp tối đa 200 ký tự và ghi chú tối đa 1.000 ký tự.");
        device.Supplier = request.Supplier?.Trim();
        device.Note = request.Note?.Trim();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task UpdateTypeAsync(int id, UpdateInventoryTypeRequest request, CancellationToken ct)
    {
        var title = request.Title?.Trim().Normalize();
        if (string.IsNullOrEmpty(title) || title.Length > 200 || request.Measurements is not { Length: <= 30 } ||
            request.Measurements.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 150))
            throw new ValidationException("Nhập tên thiết bị và tối đa 30 chức năng đo hợp lệ.");
        var image = request.Image is null ? null : EvidenceImages.Decode([request.Image]).Single();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockFirmwareCatalogAsync(ct);
        if (request.DriverCode is not null || request.SensorBoardCode is not null || request.DeploymentRole is not null)
            await FlightReservation.LockAsync(db, ct);
        var type = await LockHiddenTypeAsync(id, ct);
        var originalRole = type.DeploymentRole;
        var originalFirmwareId = type.FirmwareDriverId;
        if (request.CategoryId is int categoryId)
        {
            if (request.RemoveCategory || !await db.Set<InventoryCategory>().AnyAsync(x => x.Id == categoryId, ct))
                throw new ValidationException("Danh mục thiết bị không hợp lệ.");
            type.CategoryId = categoryId;
        }
        else if (request.RemoveCategory) type.CategoryId = null;
        if (request.DeploymentRole is { } role)
        {
            if (role is not ("" or "UAV" or "UAV_GATEWAY" or "SENSOR_GATEWAY" or "SENSOR" or "OTHER"))
                throw new ValidationException("Chọn loại nghiệp vụ hợp lệ cho SKU.");
            type.DeploymentRole = role.Length == 0 ? null : role;
        }
        var oldProfile = (InstallationHardwareCatalog.CanonicalDriverCode(type.DriverCode), type.SensorBoardCode);
        if (request.DriverCode is not null)
            type.DriverCode = InstallationHardwareCatalog.CanonicalDriverCode(CatalogCode(request.DriverCode));
        if (request.SensorBoardCode is not null) type.SensorBoardCode = CatalogCode(request.SensorBoardCode);
        type.SensorBoardCode = InstallationHardwareCatalog.DefaultBoard(type.DeploymentRole, type.SensorBoardCode);
        InstallationHardwareCatalog.ValidateSku(type.DeploymentRole, type.DriverCode, type.SensorBoardCode);
        var firmwareId = request.FirmwareDriverId == 0 ? null : request.FirmwareDriverId ?? type.FirmwareDriverId;
        if (request.FirmwareDriverId < 0 || firmwareId.HasValue && type.DeploymentRole != "SENSOR")
            throw new ValidationException("Driver firmware chỉ áp dụng cho SKU cảm biến.");
        if (firmwareId.HasValue && firmwareId != type.FirmwareDriverId &&
            !await db.SensorDriverDefinitions.AnyAsync(x => x.Id == firmwareId && x.Status == "ACTIVE", ct))
            throw new ValidationException("Chọn driver firmware đã phát hành và đang ACTIVE.");
        type.FirmwareDriverId = firmwareId;
        var profileChanged = oldProfile != (InstallationHardwareCatalog.CanonicalDriverCode(type.DriverCode), type.SensorBoardCode);
        if ((originalRole != type.DeploymentRole || originalFirmwareId != firmwareId || profileChanged) &&
            await db.Set<InventoryDevice>().AnyAsync(x => x.ProductId == id && x.Status == InventoryDeviceStatus.Issued, ct))
            throw new ConflictException("SKU có thiết bị đã xuất. Giữ nguyên vai trò, bo mạch và trình điều khiển để không ảnh hưởng đến vườn đang thuê.");
        var driver = InstallationHardwareCatalog.Driver(type.DriverCode);
        var measurements = JsonSerializer.Serialize(NormalizeMeasurements(driver?.Measurements.ToArray() ?? request.Measurements));
        type.Title = title;
        type.MeasurementsJson = measurements;
        if (request.TechnicalSpecifications is not null)
        {
            var specifications = NormalizeSpecifications(request.TechnicalSpecifications);
            if (specifications?.Length > 2000) throw new ValidationException("Thông số kỹ thuật tối đa 2.000 ký tự.");
            type.TechnicalSpecifications = specifications;
        }
        if (request.RemoveImage)
        {
            if (image is not null) throw new ValidationException("Chỉ chọn thay ảnh hoặc xóa ảnh.");
            type.Image = null;
            type.ImageType = null;
        }
        if (image is not null)
        {
            type.Image = image.Content;
            type.ImageType = image.ContentType;
        }
        await db.SaveChangesAsync(ct);
        if (profileChanged)
            await InvalidateInstallationHardwareAsync(id, ct);
        await db.PublicContent.Where(product => product.InventoryDeviceTypeId == id).ExecuteUpdateAsync(update => update
            .SetProperty(product => product.Title, title).SetProperty(product => product.MeasurementsJson, measurements), ct);
        await transaction.CommitAsync(ct);
    }

    private Task InvalidateInstallationHardwareAsync(int typeId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE installation_gateway_configurations AS config
            SET "HardwareInvalidatedAt" = {clock.GetUtcNow()}
            WHERE config."SupersededAt" IS NULL AND config."HardwareInvalidatedAt" IS NULL
              AND EXISTS (
                SELECT 1
                FROM installation_device_setups AS setup
                JOIN installation_stock_serials AS serial ON serial."Id" = setup."StockSerialId"
                JOIN inventory_devices AS device ON device."Id" = serial."InventoryDeviceId"
                WHERE device."ProductId" = {typeId} AND (
                    setup."Id" = config."SensorGatewaySetupId" OR
                    config."PayloadJson" @> jsonb_build_object('sensors',
                        jsonb_build_array(jsonb_build_object('setupId', setup."Id")))
                )
              )
            """, ct);

    public async Task<PagedResult<StockEvent>> HistoryAsync(string? search, PageQuery page, CancellationToken ct, int? movementId = null)
    {
        var query = db.Set<StockMovement>().AsNoTracking();
        if (movementId.HasValue) query = query.Where(x => x.Id == movementId.Value);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Device.DeviceCode.Contains(search));
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize)
            .Select(x => new StockEvent(x.Id, x.Device.StockImportId, x.Device.DeviceCode, x.ActorId, x.CreatedAt,
                x.PreviousStatus, x.Status, x.Reason,
                db.Set<InstallationStockReport>().Where(report => report.Id == x.InstallationStockReportId)
                    .Select(report => (int?)report.JobId).FirstOrDefault(),
                db.Set<InstallationStockReport>().Where(report => report.Id == x.InstallationStockReportId)
                    .Select(report => report.Job.InstallationRequest.Farm.Name).FirstOrDefault(),
                (from serial in db.Set<InstallationStockSerial>()
                 join setup in db.Set<InstallationDeviceSetup>() on serial.Id equals setup.StockSerialId
                 join zone in db.Zones on setup.ZoneId equals (int?)zone.Id
                 where serial.ReportId == x.InstallationStockReportId && serial.InventoryDeviceId == x.Device.Id
                 orderby setup.Id descending
                 select zone.Name).FirstOrDefault(),
                (from serial in db.Set<InstallationStockSerial>()
                 join fault in db.Set<InstallationDeviceFault>() on serial.Id equals fault.StockSerialId
                 where serial.ReportId == x.InstallationStockReportId && serial.InventoryDeviceId == x.Device.Id
                 select fault.Reason).FirstOrDefault())).ToArrayAsync(ct);
        return new(items, count, page.Page, page.PageSize);
    }

    public async Task<PagedResult<StockReceiptSummary>> ReceiptsAsync(PageQuery page, CancellationToken ct)
    {
        var query = db.Set<StockImport>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(page.Search))
            query = query.Where(receipt => receipt.Code != null && receipt.Code.Contains(page.Search) ||
                receipt.Devices.Any(device => device.DeviceCode.Contains(page.Search)));
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize)
            .Select(x => new StockReceiptSummary(x.Id, x.ActorId, x.CreatedAt, x.SourceFile, x.Devices.Count,
                x.Devices.Any(d => d.PurchasePrice.HasValue) ? x.Devices.Sum(d => d.PurchasePrice) : null, x.Code)).ToArrayAsync(ct);
        return new(items, count, page.Page, page.PageSize);
    }

    public async Task<StockReceipt> ReceiptAsync(int id, CancellationToken ct)
    {
        var receipt = await db.Set<StockImport>().AsNoTracking().Include(x => x.Devices).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy phiếu nhập kho.");
        var devices = receipt.Devices.OrderBy(x => x.Id).ToArray();
        var total = devices.Any(x => x.PurchasePrice.HasValue) ? devices.Sum(x => x.PurchasePrice) : null;
        return new(receipt.Id, receipt.ActorId, receipt.CreatedAt, receipt.SourceFile, devices.Length, total, devices, receipt.Code);
    }

    public Task<StockImportRow[]> PreviewAsync(StockEntry[] entries, CancellationToken ct) =>
        PreviewEntriesAsync(entries, false, ct);

    private async Task<StockImportRow[]> PreviewEntriesAsync(StockEntry[] entries, bool automatic, CancellationToken ct)
    {
        if (entries is not { Length: >= 1 and <= 500 })
            throw new ValidationException("Nhập từ 1 đến 500 thiết bị mỗi phiếu.");
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        var skus = entries.Where(x => !string.IsNullOrWhiteSpace(x?.Sku)).Select(x => x.Sku.Trim().ToUpperInvariant()).Distinct().ToArray();
        var codes = entries.Where(x => !string.IsNullOrWhiteSpace(x?.DeviceCode)).Select(x => x.DeviceCode!)
            .GroupBy(x => x, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Count(), StringComparer.Ordinal);
        var codeList = codes.Keys.ToArray();
        var products = await db.Set<InventoryDeviceType>().AsNoTracking().Where(x => x.Sku != null && skus.Contains(x.Sku))
            .ToDictionaryAsync(x => x.Sku!, ct);
        var firmware = await FirmwareSelectionsAsync(entries, ct);
        var groupErrors = entries.Where(x => !string.IsNullOrWhiteSpace(x?.Sku)).GroupBy(x => NormalizeSku(x.Sku))
            .ToDictionary(group => group.Key, group => ValidateType(group, products.GetValueOrDefault(group.Key)) ??
                ValidateFirmware(group, products.GetValueOrDefault(group.Key), firmware));
        var existing = await db.Set<InventoryDevice>().AsNoTracking().Where(x => codeList.Contains(x.DeviceCode))
            .Select(x => x.DeviceCode).ToListAsync(ct);
        return entries.Select((entry, index) =>
        {
            string? error = null;
            if (entry is null || string.IsNullOrWhiteSpace(entry.Sku) || entry.Sku.Length > 64 ||
                (!automatic && (string.IsNullOrWhiteSpace(entry.DeviceCode) || entry.DeviceCode.Length > 120 ||
                entry.DeviceCode != entry.DeviceCode.Trim() || entry.DeviceCode.Any(char.IsControl))) ||
                entry.PurchasePrice is < 0 or > 999999999999999999m ||
                (entry.PurchasePrice is decimal price && price != decimal.Truncate(price)) ||
                entry.BatchCode?.Length > 120 || entry.Supplier?.Length > 200 || entry.Note?.Length > 1000 ||
                entry.ImportDate > today)
                error = "Thông tin nhập kho không hợp lệ.";
            else if (!automatic && codes[entry.DeviceCode!] > 1) error = "Mã thiết bị trùng trong phiếu.";
            else if (!automatic && existing.Contains(entry.DeviceCode!)) error = "Mã thiết bị đã có trong kho.";
            else error = groupErrors[NormalizeSku(entry.Sku)];
            return new StockImportRow(entry?.SourceRow ?? index + 1, entry, error);
        }).ToArray();
    }

    public async Task<int> ImportAsync(StockEntry[] entries, int actorId, CancellationToken ct, string? sourceFile = null,
        bool newType = false, int? quantity = null,
        string[]? serials = null, Guid? requestId = null)
    {
        if (requestId == Guid.Empty) throw new ValidationException("Mã yêu cầu nhập kho không hợp lệ.");
        if (serials is not null || quantity is null or < 1 or > 500)
            throw new ValidationException([new("quantity", "Nhập số lượng từ 1 đến 500 để hệ thống tự cấp serial.")]);
        if (entries is not [{ DeviceCode: null }])
            throw new ValidationException("Chọn một SKU và không nhập serial thủ công.");
        if (string.IsNullOrWhiteSpace(entries[0].BatchCode) || entries[0].BatchCode!.Length > 120)
            throw new ValidationException([new("batchCode", "Nhập mã lô hợp lệ.")]);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await InventorySerialAllocator.LockImportsAsync(db, ct);
        // Resolve retries under the import lock before checking mutable SKU or stock state.
        string? requestHash = null;
        if (requestId.HasValue)
        {
            requestHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { entries, newType, quantity, serials })));
            var existing = await db.Set<StockImport>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.ActorId == actorId && x.RequestId == requestId, ct);
            if (existing is not null)
            {
                if (existing.RequestHash != requestHash)
                    throw new ConflictException("Mã yêu cầu đã dùng cho nội dung khác. Kiểm tra lịch sử phiếu nhập.");
                return existing.Id;
            }
        }
        await LockFirmwareCatalogAsync(ct);
        var preview = await PreviewEntriesAsync(entries, true, ct);
        var invalid = preview.FirstOrDefault(x => x.Error != null);
        if (invalid is not null)
            throw new ValidationException($"Dòng {invalid.Row}: {invalid.Error}");
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var skus = entries.Select(x => x.Sku.Trim().ToUpperInvariant()).Distinct().ToArray();
        var products = await db.Set<InventoryDeviceType>().Where(x => x.Sku != null && skus.Contains(x.Sku))
            .ToDictionaryAsync(x => x.Sku!, ct);
        await RentalStock.LockTypesAsync(db, products.Values.Select(x => x.Id).ToArray(), ct);
        foreach (var type in products.Values) await db.Entry(type).ReloadAsync(ct);
        var firmware = await FirmwareSelectionsAsync(entries, ct);
        if (newType && products.Count > 0)
            throw new ConflictException("SKU đã có trong kho. Chọn Nhập thêm thiết bị đã có.");
        var metadata = entries[0];
        if (metadata.CategoryId.HasValue || metadata.DeploymentRole is not null)
        {
            if (!newType || metadata.DeploymentRole is not (null or "UAV" or "UAV_GATEWAY" or "SENSOR_GATEWAY" or "SENSOR" or "OTHER"))
                throw new ValidationException("Chỉ chọn danh mục và vai trò hợp lệ khi tạo SKU mới.");
            if (metadata.CategoryId.HasValue && !await db.Set<InventoryCategory>().AnyAsync(c => c.Id == metadata.CategoryId, ct))
                throw new ValidationException("Danh mục thiết bị không tồn tại.");
        }
        foreach (var group in entries.GroupBy(x => NormalizeSku(x.Sku)))
        {
            if (products.TryGetValue(group.Key, out var existingType))
            {
                if (!existingType.Active) throw new ValidationException("SKU đã ngừng hoạt động.");
                var error = ValidateType(group, existingType) ?? ValidateFirmware(group, existingType, firmware);
                if (error is not null) throw new ValidationException(error);
                continue;
            }
            var image = group.First().Image is { } photo ? EvidenceImages.Decode([photo]).Single() : null;
            var driverCode = group.Select(x => InstallationHardwareCatalog.CanonicalDriverCode(CatalogCode(x.DriverCode)))
                .OfType<string>().FirstOrDefault();
            var boardCode = InstallationHardwareCatalog.DefaultBoard(metadata.DeploymentRole,
                group.Select(x => CatalogCode(x.SensorBoardCode)).OfType<string>().FirstOrDefault());
            var firmwareId = group.Select(x => x.FirmwareDriverId).FirstOrDefault(x => x > 0);
            var type = new InventoryDeviceType { Sku = group.Key, Title = group.First(x => !string.IsNullOrWhiteSpace(x.Title)).Title!.Trim().Normalize(),
                DriverCode = driverCode, SensorBoardCode = boardCode, FirmwareDriverId = firmwareId,
                CategoryId = metadata.CategoryId,
                DeploymentRole = metadata.DeploymentRole ?? (driverCode is not null || firmwareId.HasValue ? "SENSOR" : boardCode is not null ? "SENSOR_GATEWAY" : null),
                MeasurementsJson = JsonSerializer.Serialize(NormalizeMeasurements(
                    InstallationHardwareCatalog.Driver(driverCode)?.Measurements.ToArray() ?? group.FirstOrDefault(x => x.Measurements is not null)?.Measurements)),
                TechnicalSpecifications = group.Select(x => NormalizeSpecifications(x.TechnicalSpecifications)).FirstOrDefault(x => x is not null),
                Image = image?.Content, ImageType = image?.ContentType };
            InstallationHardwareCatalog.ValidateSku(type.DeploymentRole, driverCode, boardCode);
            if (firmwareId.HasValue && type.DeploymentRole != "SENSOR")
                throw new ValidationException("Chỉ cảm biến được chọn driver firmware.");
            db.Add(type);
            products.Add(group.Key, type);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_inventory_type_sku" })
        { throw new ConflictException("SKU vừa được nhập bởi phiên khác. Hãy kiểm tra lại phiếu."); }
        var receipt = new StockImport { Code = NewReceiptCode(), ActorId = actorId, CreatedAt = now, SourceFile = sourceFile, RequestId = requestId, RequestHash = requestHash };
        var typeIds = products.Values.Select(x => x.Id).ToArray();
        await RentalStock.LockTypesAsync(db, typeIds, ct);
        var entry = entries[0];
        var batch = await InventorySerialAllocator.CanonicalBatchAsync(db, entry.BatchCode!, ct);
        var product = products[NormalizeSku(entry.Sku)];
        var allocated = await InventorySerialAllocator.AllocateAsync(db, product, batch, quantity.Value, ct);
        foreach (var serial in allocated)
            AddReceivedDevice(receipt, product.Id, serial, entry.ImportDate ?? today,
                entry.PurchasePrice, batch, entry.Supplier, entry.Note);
        db.Add(receipt);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_inventory_device_code" or "ux_inventory_serial_prefix" })
        {
            throw new ConflictException("Một hoặc nhiều mã thiết bị đã có trong kho.");
        }
        await RentalStock.GrantInstallationSupplementsAsync(db, typeIds, now, ct);
        await transaction.CommitAsync(ct);
        return receipt.Id;
    }

    private static string NewReceiptCode() => $"PN-{Guid.NewGuid():N}";

    private void AddReceivedDevice(StockImport receipt, int productId, string serial, DateOnly date,
        decimal? price, string? batch, string? supplier, string? note)
    {
        var device = new InventoryDevice
        {
            ProductId = productId, DeviceCode = serial, ImportDate = date, PurchasePrice = price, BatchCode = batch,
            Supplier = supplier, Note = note, Status = InventoryDeviceStatus.Available
        };
        receipt.Devices.Add(device);
        db.Add(new StockMovement { Device = device, ActorId = receipt.ActorId, CreatedAt = receipt.CreatedAt, Status = device.Status });
    }

    private static string NormalizeSku(string sku) => sku.Trim().ToUpperInvariant();
    // Same transaction lock as publication/deprecation in DriverCatalogRepository.
    private Task LockFirmwareCatalogAsync(CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);

    private Task<Dictionary<int, string>> FirmwareSelectionsAsync(StockEntry[] entries, CancellationToken ct)
    {
        var ids = entries.Where(x => x is not null).Select(x => x.FirmwareDriverId).OfType<int>().Distinct().ToArray();
        return db.SensorDriverDefinitions.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Status, ct);
    }

    private static string? ValidateFirmware(IEnumerable<StockEntry> entries, InventoryDeviceType? current,
        IReadOnlyDictionary<int, string> statuses)
    {
        var ids = entries.Select(x => x.FirmwareDriverId).OfType<int>().Distinct().ToArray();
        if (ids.Length == 0) return null; // Existing serials inherit SKU; legacy data stays unconfigured.
        if (ids.Length > 1 || ids[0] <= 0 || current is not null && ids[0] != current.FirmwareDriverId)
            return "Driver firmware mâu thuẫn trong SKU. Đổi driver tại thông tin loại thiết bị, không đổi theo serial.";
        if (entries.Any(x => CatalogCode(x.SensorBoardCode) is not null) ||
            current is not null && current.DeploymentRole != "SENSOR")
            return "Driver firmware chỉ áp dụng cho SKU cảm biến.";
        if (!statuses.TryGetValue(ids[0], out var status) || current is null && status != "ACTIVE")
            return "Chọn driver firmware đã phát hành và đang ACTIVE.";
        return null;
    }
    private static string? CatalogCode(string? code) => string.IsNullOrWhiteSpace(code) ? null : code.Trim();
    private static string? NormalizeSpecifications(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Normalize().ReplaceLineEndings("\n");

    private static string[] NormalizeMeasurements(string[]? measurements) =>
        (measurements ?? []).Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => string.Join(" ", x.Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();

    private static string? ValidateType(IEnumerable<StockEntry> entries, InventoryDeviceType? current)
    {
        var drivers = entries.Select(x => InstallationHardwareCatalog.CanonicalDriverCode(CatalogCode(x.DriverCode)))
            .OfType<string>().Distinct().ToArray();
        var boards = entries.Select(x => CatalogCode(x.SensorBoardCode)).OfType<string>().Distinct().ToArray();
        if (drivers.Length > 1 || boards.Length > 1 || drivers.Length + boards.Length > 1 ||
            drivers.Any(code => InstallationHardwareCatalog.Driver(code) is null ||
                current is not null && code != InstallationHardwareCatalog.CanonicalDriverCode(current.DriverCode)) ||
            boards.Any(code => InstallationHardwareCatalog.Board(code) is null || current is not null && code != current.SensorBoardCode))
            return "Driver hoặc profile board không hợp lệ hoặc mâu thuẫn trong cùng SKU.";
        var specifications = entries.Select(x => NormalizeSpecifications(x.TechnicalSpecifications))
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (specifications.Any(x => x.Length > 2000)) return "Thông số kỹ thuật tối đa 2.000 ký tự.";
        if (specifications.Length > 1 || (current is not null && specifications.Any(x => x != current.TechnicalSpecifications)))
            return "Thông số kỹ thuật mâu thuẫn trong cùng SKU hoặc khác dữ liệu kho. Hãy kiểm tra lại.";
        var titles = entries.Where(x => !string.IsNullOrWhiteSpace(x.Title)).Select(x => x.Title!.Trim().Normalize()).Distinct().ToArray();
        var measurements = entries.Where(x => x.Measurements is not null).Select(x => NormalizeMeasurements(x.Measurements)).ToArray();
        var driver = InstallationHardwareCatalog.Driver(current?.DriverCode ?? drivers.SingleOrDefault());
        if (driver is not null && measurements.Any(values => !values.SequenceEqual(
                NormalizeMeasurements(driver.Measurements.ToArray()), StringComparer.OrdinalIgnoreCase)))
            return "Chức năng đo trong phiếu không khớp catalog driver của SKU.";
        var images = entries.Where(x => x.Image is not null).Select(x => x.Image!).Distinct().ToArray();
        if (titles.Any(x => x.Length > 200) || titles.Length > 1 || (current is not null && titles.Any(x => x != current.Title)))
            return "Tên thiết bị mâu thuẫn trong cùng SKU.";
        if (measurements.Any(x => x.Length > 30 || x.Any(value => value.Length > 150)) ||
            measurements.Skip(1).Any(x => !x.SequenceEqual(measurements[0], StringComparer.OrdinalIgnoreCase)) ||
            (current is not null && measurements.Any(x => !x.SequenceEqual(
                NormalizeMeasurements(JsonSerializer.Deserialize<string[]>(current.MeasurementsJson ?? "[]")), StringComparer.OrdinalIgnoreCase))))
            return "Chức năng đo không hợp lệ hoặc mâu thuẫn trong cùng SKU.";
        if (current is null && (titles.Length != 1 || images.Length > 1))
            return "SKU mới cần tên và tối đa một ảnh đại diện.";
        try { foreach (var image in images) EvidenceImages.Decode([image]); }
        catch (ValidationException exception) { return exception.Message; }
        return null;
    }

    public async Task ChangeStatusAsync(int id, StockStatusRequest request, int actorId, CancellationToken ct)
    {
        if (request.Status is not (InventoryDeviceStatus.Available or InventoryDeviceStatus.Damaged or InventoryDeviceStatus.Retired or InventoryDeviceStatus.WaitingRepair) ||
            string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > (request.InspectionPassed ? 970 : 1000))
            throw new ValidationException("Trạng thái hoặc lý do không hợp lệ.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var typeId = await db.Set<InventoryDevice>().Where(device => device.Id == id)
            .Select(device => (int?)device.ProductId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy thiết bị kho.");
        var types = await RentalStock.LockTypesAsync(db, [typeId], ct);
        var type = types.Single();
        var device = await db.Set<InventoryDevice>().SingleAsync(row => row.Id == id, ct);
        if (device.Status == InventoryDeviceStatus.Issued ||
            await RentalStock.ClaimedDeviceIds(db).ContainsAsync(id, ct))
            throw new ConflictException("Thiết bị đang được giữ hoặc đã xuất cho công việc.");
        if (device.Status != request.ExpectedStatus || device.Status == request.Status || device.Status == InventoryDeviceStatus.Retired)
            throw new ConflictException("Không thể chuyển trạng thái thiết bị. Vui lòng tải lại dữ liệu.");
        var source = await db.Set<InstallationStockSerial>().Where(row => row.InventoryDeviceId == id && row.ReleasedAt != null)
            .OrderByDescending(row => row.ReleasedAt).Select(row => (int?)row.ReportId).FirstOrDefaultAsync(ct);
        if (request.Status == InventoryDeviceStatus.WaitingRepair && device.Status != InventoryDeviceStatus.Damaged)
            throw new ConflictException("Chỉ thiết bị lỗi đang chờ kiểm tra mới được chuyển sang chờ sửa chữa.");
        if (request.Status == InventoryDeviceStatus.Available &&
            (device.Status is InventoryDeviceStatus.WaitingRepair or InventoryDeviceStatus.Damaged) &&
            !request.InspectionPassed)
            throw new ConflictException("Xác nhận thiết bị đã kiểm tra hoạt động tốt và ghi nội dung kiểm tra trước khi nhập lại kho.");
        if (device.Status == InventoryDeviceStatus.Available)
        {
            var balance = await RentalStock.Balances(db).SingleAsync(row => row.TypeId == typeId, ct);
            if (balance.Available == 0 && balance.Held > 0)
                throw new ConflictException($"Không thể giảm tồn {type.Title} (SKU {type.Sku}): đang giữ {balance.Held}, khả dụng 0.");
        }
        db.Add(new StockMovement { Device = device, ActorId = actorId, CreatedAt = clock.GetUtcNow(),
            InstallationStockReportId = source, PreviousStatus = device.Status, Status = request.Status,
            Reason = request.InspectionPassed && request.Status == InventoryDeviceStatus.Available
                ? "Kiểm tra hoạt động đạt: " + request.Reason.Trim() : request.Reason.Trim() });
        device.Status = request.Status;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Trạng thái đã thay đổi. Vui lòng tải lại dữ liệu."); }
        if (request.Status == InventoryDeviceStatus.Available)
            await RentalStock.GrantInstallationSupplementsAsync(db, [typeId], clock.GetUtcNow(), ct);
        await transaction.CommitAsync(ct);
    }
}

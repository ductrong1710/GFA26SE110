using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;
using static FarmMonitoring.Application.Interfaces.InventoryWorkbookLayout;

namespace FarmMonitoring.Api.Contracts;

internal static class InventoryThreeSheetWorkbook
{
    private static readonly string[] CategoryHeaders = ["Mã danh mục", "Tên danh mục"];
    private static readonly string[] ProductHeaders = ["SKU", "Mã danh mục", "Tên sản phẩm", "Hình ảnh", "Mô tả", "DriverCode",
        "Chức năng đo", "Thông số kỹ thuật", "Loại thiết bị", "BoardProfile", "FirmwareDriverId"];
    private static readonly string[] SerialHeaders = ["Mã phiếu nhập", "Ngày nhập", "SKU", "Serial", "Giá nhập", "Lô hàng", "Nhà cung cấp", "Ghi chú"];

    public static byte[] Template()
    {
        using var workbook = new XLWorkbook();
        var categories = AddSheet(workbook, Categories, CategoryHeaders);
        var products = AddSheet(workbook, Products, ProductHeaders);
        var serials = AddSheet(workbook, Serials, SerialHeaders);
        categories.Cell("A1").CreateComment().AddText("Tạo mỗi danh mục một dòng. Ví dụ mã CAM-BIEN, tên Cảm biến.");
        products.Cell("A1").CreateComment().AddText("Mỗi SKU một dòng. Ví dụ DHT11-01 thuộc CAM-BIEN. SKU có sẵn có thể nhập thẳng ở Nhap_Kho_Serial.");
        products.Cell("D1").CreateComment().AddText("Chèn ảnh PNG hoặc JPEG dạng Đặt trên ô, với góc trên trái trong cột D trên cùng dòng SKU.");
        products.Cell("F1").CreateComment().AddText("Chọn DriverCode theo catalog cho cảm biến. Cột chức năng đo sẽ hiện theo driver.");
        products.Cell("I1").CreateComment().AddText("Chọn SENSOR, SENSOR_GATEWAY, UAV, UAV_GATEWAY hoặc OTHER. SENSOR_GATEWAY cần BoardProfile.");
        products.Cell("K1").CreateComment().AddText("ID driver firmware đã phát hành cho SKU SENSOR; để trống kế thừa SKU cũ. Khác với DriverCode lắp đặt.");
        serials.Cell("A1").CreateComment().AddText("Mỗi dòng là một serial. Lặp mã phiếu và ngày nhập cho các serial của cùng phiếu.");
        serials.Cell("B1").CreateComment().AddText("Ngày nhập dạng yyyy-MM-dd. Giá nhập là số nguyên VND và chỉ dùng cho nhập kho.");
        serials.Column(2).Style.NumberFormat.Format = "yyyy-mm-dd";
        serials.Column(5).Style.NumberFormat.Format = "0";
        products.Column(3).Width = 35;
        products.Columns(5, 8).Width = 29;

        var options = InstallationHardwareCatalog.Options;
        CatalogList(workbook, products, 12, "InventoryDrivers", options.Drivers.Select(x => x.Code), 6);
        CatalogList(workbook, products, 13, "InventoryBoards", options.Boards.Select(x => x.Code), 10);
        CatalogList(workbook, products, 14, "InventoryRoles", ["SENSOR", "SENSOR_GATEWAY", "UAV", "UAV_GATEWAY", "OTHER"], 9);
        for (var index = 0; index < options.Drivers.Count; index++)
        {
            var driver = options.Drivers[index];
            products.Cell(index + 1, 16).Value = driver.Code;
            products.Cell(index + 1, 17).Value = string.Join("; ", driver.Measurements);
        }
        workbook.DefinedNames.Add("InventoryDriverMeasurements", products.Range(1, 16, options.Drivers.Count, 17));
        products.Columns(12, 17).Hide();
        products.Column(7).Style.NumberFormat.Format = "General";
        for (var row = 2; row <= MaxRows + 1; row++)
            products.Cell(row, 7).FormulaA1 = MeasurementsFormula(row);
        workbook.DefinedNames.Add("InventoryCategoryCodes", categories.Range(2, 1, MaxRows + 1, 1));
        workbook.DefinedNames.Add("InventoryProductCodes", products.Range(2, 1, MaxRows + 1, 1));
        // References offer workbook selections while allowing an existing catalog code to be typed.
        products.Range(2, 2, MaxRows + 1, 2).CreateDataValidation().List("=InventoryCategoryCodes");
        serials.Range(2, 3, MaxRows + 1, 3).CreateDataValidation().List("=InventoryProductCodes");
        products.Range(2, 2, MaxRows + 1, 2).GetDataValidation().ShowErrorMessage = false;
        serials.Range(2, 3, MaxRows + 1, 3).GetDataValidation().ShowErrorMessage = false;
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static IXLWorksheet AddSheet(XLWorkbook workbook, string name, string[] headers)
    {
        var sheet = workbook.AddWorksheet(name);
        for (var index = 0; index < headers.Length; index++) sheet.Cell(1, index + 1).Value = headers[index];
        var heading = sheet.Range(1, 1, 1, headers.Length);
        heading.Style.Fill.BackgroundColor = XLColor.FromHtml("#145A47");
        heading.Style.Font.FontColor = XLColor.White;
        heading.Style.Font.Bold = true;
        sheet.Columns(1, headers.Length).Width = 23;
        sheet.Columns(1, headers.Length).Style.NumberFormat.Format = "@";
        sheet.SheetView.FreezeRows(1);
        return sheet;
    }

    private static void CatalogList(XLWorkbook workbook, IXLWorksheet sheet, int sourceColumn, string name,
        IEnumerable<string> values, int targetColumn)
    {
        var codes = values.ToArray();
        if (codes.Length == 0) return;
        for (var index = 0; index < codes.Length; index++) sheet.Cell(index + 1, sourceColumn).Value = codes[index];
        workbook.DefinedNames.Add(name, sheet.Range(1, sourceColumn, codes.Length, sourceColumn));
        sheet.Range(2, targetColumn, MaxRows + 1, targetColumn).CreateDataValidation().List("=" + name);
    }

    public static InventoryWorkbookInput Read(Stream input)
    {
        try
        {
            using (var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true))
                if (archive.Entries.Count > 550 || archive.Entries.Sum(entry => entry.Length) > 16 * 1024 * 1024 ||
                    archive.GetEntry("xl/vbaProject.bin") is not null)
                    throw new ValidationException("Tệp Excel vượt quá giới hạn hoặc chứa macro.");
            input.Position = 0;
            using var workbook = new XLWorkbook(input);
            var issues = new List<WorkbookIssue>();
            var categoryRows = new List<WorkbookCategory>();
            var productRows = new List<WorkbookProduct>();
            var serialRows = new List<WorkbookSerial>();
            if (workbook.Worksheets.Count != 3)
                issues.Add(new("Workbook", 1, "Sheet", "Tệp phải có đúng ba sheet theo mẫu."));

            foreach (var row in Rows(workbook, Categories, CategoryHeaders, issues))
                categoryRows.Add(new(row.RowNumber(), Key(row.Cell(1)), Value(row.Cell(2)) ?? ""));

            var productSource = Rows(workbook, Products, ProductHeaders, issues).ToArray();
            if (workbook.TryGetWorksheet(Products, out var productSheet))
            {
                foreach (var picture in productSheet.Pictures)
                {
                    var anchor = picture.TopLeftCell.Address;
                    if (anchor.ColumnNumber != 4 || anchor.RowNumber < 2 ||
                        string.IsNullOrEmpty(Value(productSheet.Cell(anchor.RowNumber, 1))))
                        issues.Add(new(Products, anchor.RowNumber, ProductHeaders[3], "Đặt ảnh ở cột D cùng dòng có SKU."));
                }
                var pictures = productSheet.Pictures.Where(x => x.TopLeftCell.Address.ColumnNumber == 4)
                    .ToLookup(x => x.TopLeftCell.Address.RowNumber);
                foreach (var row in productSource)
                {
                    var line = row.RowNumber();
                    EvidenceImageData? image = null;
                    var attached = pictures[line].ToArray();
                    if (attached.Length > 1 || !row.Cell(4).IsEmpty())
                        issues.Add(new(Products, line, ProductHeaders[3], "Ô hình ảnh chỉ hỗ trợ một ảnh PNG hoặc JPEG đặt trên ô."));
                    else if (attached.Length == 1)
                    {
                        var bytes = attached[0].ImageStream.ToArray();
                        image = new(bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71 }) ? "image/png" : "image/jpeg",
                            Convert.ToBase64String(bytes));
                    }
                    int? firmwareId = null;
                    if (Value(row.Cell(11)) is { Length: > 0 } rawFirmware)
                    {
                        if (int.TryParse(rawFirmware, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0) firmwareId = parsed;
                        else issues.Add(new(Products, line, "FirmwareDriverId", "ID driver firmware phải là số nguyên dương hoặc để trống."));
                    }
                    productRows.Add(new(line, Key(row.Cell(1)), Key(row.Cell(2)), Value(row.Cell(3)) ?? "", image, Value(row.Cell(5)),
                        InstallationHardwareCatalog.CanonicalDriverCode(Value(row.Cell(6))), Value(row.Cell(7))?.Split(';'),
                        Value(row.Cell(8)), Value(row.Cell(9)), Value(row.Cell(10)), firmwareId));
                }
            }

            foreach (var row in Rows(workbook, Serials, SerialHeaders, issues))
            {
                var line = row.RowNumber();
                var dateCell = row.Cell(2);
                var priceCell = row.Cell(5);
                DateOnly? date = null;
                decimal? price = null;
                if (!dateCell.HasFormula && dateCell.DataType == XLDataType.DateTime)
                    date = DateOnly.FromDateTime(dateCell.GetDateTime());
                else if (DateOnly.TryParseExact(Value(dateCell), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    date = parsed;
                if (Value(priceCell) is { } value)
                {
                    if ((priceCell.DataType == XLDataType.Number && priceCell.TryGetValue<decimal>(out var amount)) ||
                        decimal.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out amount))
                        price = amount;
                    else issues.Add(new(Serials, line, SerialHeaders[4], "Nhập giá nguyên bằng VND."));
                }
                serialRows.Add(new(line, Key(row.Cell(1)), date, Key(row.Cell(3)), Value(row.Cell(4), false) ?? "", price,
                    Value(row.Cell(6)), Value(row.Cell(7)), Value(row.Cell(8))));
            }
            return new(categoryRows.ToArray(), productRows.ToArray(), serialRows.ToArray(), issues.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or FormatException or
            System.Xml.XmlException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            throw new ValidationException("Không đọc được tệp Excel. Hãy dùng tệp mẫu .xlsx.");
        }
    }

    private static IEnumerable<IXLRow> Rows(XLWorkbook workbook, string name, string[] headers, List<WorkbookIssue> issues)
    {
        if (!workbook.TryGetWorksheet(name, out var sheet))
        {
            issues.Add(new(name, 1, "Sheet", "Thiếu sheet bắt buộc."));
            yield break;
        }
        var range = sheet.Range(1, 1, MaxRows + 1, headers.Length);
        var legacyProducts = name == Products && sheet.Cell(1, 11).IsEmpty();
        if (!Enumerable.Range(1, legacyProducts ? 10 : headers.Length).Select(index => Value(sheet.Cell(1, index))).SequenceEqual(legacyProducts ? headers.Take(10) : headers))
        {
            issues.Add(new(name, 1, "Tiêu đề", "Tên hoặc thứ tự cột không khớp tệp mẫu."));
            yield break;
        }
        var data = sheet.CellsUsed().Where(cell => name != Products ||
            cell.Address.ColumnNumber is not (12 or 13 or 14 or 16 or 17)).ToArray();
        var outside = data.FirstOrDefault(x => x.Address.RowNumber > MaxRows + 1 || x.Address.ColumnNumber > headers.Length);
        if (outside is not null)
            issues.Add(new(name, outside.Address.RowNumber, outside.Address.ColumnLetter, "Ô nằm ngoài cấu trúc hoặc giới hạn 500 dòng của sheet."));
        foreach (var index in range.CellsUsed().Where(cell => name != Products || !IsMeasurementsFormula(cell))
                     .Select(cell => cell.Address.RowNumber).Where(row => row > 1).Distinct().Order())
        {
            var row = sheet.Row(index);
            for (var column = 1; column <= headers.Length; column++)
            {
                var cell = row.Cell(column);
                var identity = name == Serials ? column is 1 or 3 or 4 : column == 1 || name == Products && column == 2;
                if (cell.HasFormula && (name != Products || !IsMeasurementsFormula(cell)) ||
                    !cell.IsEmpty() && identity && cell.DataType != XLDataType.Text)
                    issues.Add(new(name, index, headers[column - 1], "Dùng văn bản cho mã và không dùng công thức."));
            }
            yield return row;
        }
    }

    private static string MeasurementsFormula(int row) =>
        $"IFERROR(VLOOKUP(F{row},InventoryDriverMeasurements,2,FALSE),\"\")";

    private static bool IsMeasurementsFormula(IXLCell cell) => cell.Address.ColumnNumber == 7 && cell.HasFormula &&
        string.Equals(cell.FormulaA1, MeasurementsFormula(cell.Address.RowNumber), StringComparison.OrdinalIgnoreCase);

    private static string Key(IXLCell cell) => Value(cell)?.ToUpperInvariant() ?? "";
    private static string? Value(IXLCell cell, bool trim = true)
    {
        if (cell.IsEmpty() || cell.HasFormula) return null;
        var value = cell.GetString();
        return trim ? value.Trim().Normalize() : value;
    }
}

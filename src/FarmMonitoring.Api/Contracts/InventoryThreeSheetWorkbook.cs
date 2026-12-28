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
    private static readonly string[] CompactHeaders = ProductHeaders.Where(x => x != "Hình ảnh").ToArray();
    private static readonly string[] SerialHeaders = ["SKU", "Mã lô", "Số lượng", "Đơn giá nhập", "Ngày nhập", "Nhà cung cấp", "Ghi chú"];
    private static readonly string[] LegacyHeaders = ["Mã phiếu nhập", "Ngày nhập", "SKU", "Serial", "Giá nhập", "Lô hàng", "Nhà cung cấp", "Ghi chú"];

    private const string Lookup = "_Kho";
    private const string ProductName = "Tên sản phẩm";
    private static readonly Dictionary<string, string> Roles = new()
    {
        ["Cảm biến"] = "SENSOR", ["Gateway cảm biến"] = "SENSOR_GATEWAY", ["Gateway UAV"] = "UAV_GATEWAY",
        ["Máy bay UAV"] = "UAV", ["Khác"] = "OTHER"
    };

    public static byte[] Template(WorkbookCatalog catalog)
    {
        using var workbook = new XLWorkbook();
        var categories = AddSheet(workbook, Categories, CategoryHeaders);
        // Previously issued workbooks may still include board and firmware columns.
        var products = AddSheet(workbook, Products, ProductHeaders[..^2]);
        var serials = AddSheet(workbook, Serials, [.. SerialHeaders, ProductName]);
        categories.Cell("A1").CreateComment().AddText("Tạo mỗi danh mục một dòng. Ví dụ mã CAM-BIEN, tên Cảm biến.");
        products.Cell("A1").CreateComment().AddText("Mỗi SKU một dòng. Ví dụ DHT11-01 thuộc CAM-BIEN. SKU có sẵn có thể nhập thẳng ở Nhap_Kho.");
        products.Cell("D1").CreateComment().AddText("Không bắt buộc. Chèn một ảnh PNG hoặc JPEG dạng Đặt trên ô, góc trên trái trong cột D cùng dòng SKU. Để trống để giữ ảnh hiện có.");
        products.Cell("F1").CreateComment().AddText("Chọn mã trình điều khiển cho cảm biến. Chức năng đo được điền tự động.");
        products.Cell("I1").CreateComment().AddText("Chọn loại thiết bị. Chỉ Cảm biến cần chọn DriverCode ở cột F.");
        serials.Cell("A1").CreateComment().AddText("Mỗi dòng một SKU và mã lô. Tối đa 500 thiết bị mỗi tệp. Hệ thống tự cấp serial khi xác nhận.");
        serials.Cell("E1").CreateComment().AddText("Ngày nhập dạng yyyy-MM-dd. Các dòng cùng ngày tạo một phiếu.");
        serials.Column(5).Style.NumberFormat.Format = "yyyy-mm-dd";
        serials.Column(3).Style.NumberFormat.Format = "0";
        products.Column(3).Width = 35;
        products.Columns(4, 10).Width = 29;

        var options = InstallationHardwareCatalog.Options;
        CatalogList(workbook, products, 12, "InventoryDrivers", options.Drivers.Select(x => x.Code), 6);
        CatalogList(workbook, products, 14, "InventoryRoles", Roles.Keys, 9);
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
        var lookup = workbook.AddWorksheet(Lookup);
        var skus = catalog.Products.DistinctBy(x => x.Code, StringComparer.OrdinalIgnoreCase).ToArray();
        var codes = catalog.Categories.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        for (var i = 0; i < skus.Length; i++)
        {
            lookup.Cell(i + 2, 1).Value = skus[i].Code;
            lookup.Cell(i + 2, 2).Value = skus[i].Title;
        }
        for (var i = 0; i < codes.Length; i++) lookup.Cell(i + 2, 3).Value = codes[i];
        AddChoices(workbook, lookup, Products, "InventoryProductCodes", skus.Length, "A", "D", "E");
        AddChoices(workbook, lookup, Categories, "InventoryCategoryCodes", codes.Length, "C", "F", "G");
        lookup.Hide();
        serials.Column(8).Width = 48;
        serials.Column(8).Style.NumberFormat.Format = "General";
        serials.Cell("H1").CreateComment().AddText("Tự hiện theo SKU. Không cần nhập cột này.");
        for (var row = 2; row <= MaxRows + 1; row++)
            serials.Cell(row, 8).FormulaA1 = NameFormula(row);
        products.Range(2, 2, MaxRows + 1, 2).CreateDataValidation().List("=InventoryCategoryCodes");
        serials.Range(2, 1, MaxRows + 1, 1).CreateDataValidation().List("=InventoryProductCodes");
        products.Range(2, 2, MaxRows + 1, 2).GetDataValidation().ShowErrorMessage = false;
        serials.Range(2, 1, MaxRows + 1, 1).GetDataValidation().ShowErrorMessage = false;
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static string NameFormula(int row) =>
        $"IFERROR(INDEX({Lookup}!B:B,MATCH(UPPER(TRIM(A{row})),InventoryProductCodes,0)+1),\"\")";

    // Keep the database snapshot first. Rank only the first occurrence of a new code,
    // then compact gaps without requiring dynamic-array functions in desktop Excel.
    private static void AddChoices(XLWorkbook book, IXLWorksheet sheet, string source, string name,
        int count, string list, string raw, string rank)
    {
        var last = MaxRows + 1;
        var first = count + 2;
        for (var row = 2; row <= last; row++)
        {
            var item = $"{raw}{row}";
            var unique = count == 0 ? "" : $"COUNTIF({list}$2:{list}${first - 1},{item})=0,";
            sheet.Cell(item).FormulaA1 = $"UPPER(TRIM({source}!A{row}&\"\"))";
            sheet.Cell($"{rank}{row}").FormulaA1 =
                $"IF(AND({item}<>\"\",{unique}COUNTIF({raw}$2:{item},{item})=1),COUNT({rank}$1:{rank}{row - 1})+1,\"\")";
            var index = $"MATCH({row - 1},{rank}$2:{rank}${last},0)";
            sheet.Cell($"{list}{count + row}").FormulaA1 = $"IFERROR(INDEX({raw}$2:{raw}${last},{index}),\"\")";
            if (source == Products)
                sheet.Cell($"B{count + row}").FormulaA1 = $"IFERROR(INDEX({Products}!C$2:C${last},{index})&\"\",\"\")";
        }
        book.DefinedNames.Add(name, $"OFFSET({Lookup}!${list}$2,0,0,MAX(1,{count}+COUNT({Lookup}!${rank}$2:${rank}${last})),1)");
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
            if (workbook.Worksheets.Count != 3 && !(workbook.Worksheets.Count == 4 && workbook.TryGetWorksheet(Lookup, out var support) && support.Visibility != XLWorksheetVisibility.Visible))
                issues.Add(new("Workbook", 1, "Sheet", "Tệp phải có đúng ba sheet theo mẫu."));

            foreach (var row in Rows(workbook, Categories, CategoryHeaders, issues))
                categoryRows.Add(new(row.RowNumber(), InventoryCategoryRules.Code(Value(row.Cell(1))), InventoryCategoryRules.Name(Value(row.Cell(2)))));

            var legacy = workbook.TryGetWorksheet(LegacySerials, out _);
            if (legacy) issues.Add(new(LegacySerials, 1, "Mẫu cũ", "Chỉ xem trước. Hãy chuyển sang mẫu Nhap_Kho theo số lượng để hệ thống tự cấp serial."));
            // Early quantity templates omitted the optional image column.
            var compact = !legacy && workbook.TryGetWorksheet(Products, out var sheet) && Value(sheet.Cell("D1")) == CompactHeaders[3];
            var productSource = Rows(workbook, Products, compact ? CompactHeaders : ProductHeaders, issues).ToArray();
            if (workbook.TryGetWorksheet(Products, out var productSheet))
            {
                foreach (var picture in productSheet.Pictures)
                {
                    var anchor = picture.TopLeftCell.Address;
                    if (compact || anchor.ColumnNumber != 4 || anchor.RowNumber < 2 ||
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
                    if (!compact && (attached.Length > 1 || Value(row.Cell(4)) is { } text && !text.Equals("NULL", StringComparison.OrdinalIgnoreCase)))
                        issues.Add(new(Products, line, ProductHeaders[3], "Ô hình ảnh chỉ hỗ trợ một ảnh PNG hoặc JPEG đặt trên ô."));
                    else if (!compact && attached.Length == 1)
                    {
                        var bytes = attached[0].ImageStream.ToArray();
                        image = new(bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71 }) ? "image/png" : "image/jpeg",
                            Convert.ToBase64String(bytes));
                    }
                    var shift = compact ? 1 : 0;
                    int? firmwareId = null;
                    if (Value(row.Cell(11 - shift)) is { Length: > 0 } rawFirmware)
                    {
                        if (int.TryParse(rawFirmware, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0) firmwareId = parsed;
                        else issues.Add(new(Products, line, "FirmwareDriverId", "ID driver firmware phải là số nguyên dương hoặc để trống."));
                    }
                    productRows.Add(new(line, Key(row.Cell(1)), InventoryCategoryRules.Code(Value(row.Cell(2))), Value(row.Cell(3)) ?? "", image, Value(row.Cell(5 - shift)),
                        InstallationHardwareCatalog.CanonicalDriverCode(Value(row.Cell(6 - shift))), Value(row.Cell(7 - shift))?.Split(';'),
                        Value(row.Cell(8 - shift)), Roles.GetValueOrDefault(Value(row.Cell(9 - shift)) ?? "") ?? Value(row.Cell(9 - shift)), Value(row.Cell(10 - shift)), firmwareId));
                }
            }

            var named = workbook.TryGetWorksheet(Serials, out var stock) && Value(stock.Cell("H1")) == ProductName;
            string[] stockHeaders = named ? [.. SerialHeaders, ProductName] : SerialHeaders;
            foreach (var row in Rows(workbook, legacy ? LegacySerials : Serials, legacy ? LegacyHeaders : stockHeaders, issues))
            {
                var line = row.RowNumber();
                var dateCell = row.Cell(legacy ? 2 : 5);
                var priceCell = row.Cell(legacy ? 5 : 4);
                DateOnly? date = null;
                decimal? price = null;
                if (!dateCell.HasFormula && dateCell.DataType == XLDataType.DateTime)
                    date = DateOnly.FromDateTime(dateCell.GetDateTime());
                else if (DateOnly.TryParseExact(Value(dateCell), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    date = parsed;
                if (Value(priceCell) is { } value)
                {
                    if (priceCell.DataType == XLDataType.Number && Math.Abs(priceCell.GetDouble()) >= 1e15)
                        issues.Add(new(Serials, line, "Đơn giá nhập", "Nhập giá từ 16 chữ số dưới dạng văn bản để Excel không làm tròn."));
                    else if ((priceCell.DataType == XLDataType.Number && priceCell.TryGetValue<decimal>(out var amount)) ||
                        decimal.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out amount))
                        price = amount;
                    else issues.Add(new(Serials, line, "Đơn giá nhập", "Nhập giá nguyên bằng VND."));
                }
                if (!legacy)
                {
                    int.TryParse(Value(row.Cell(3)), NumberStyles.None, CultureInfo.InvariantCulture, out var quantity);
                    serialRows.Add(new(line, "", date, Key(row.Cell(1)), "", price, Key(row.Cell(2)),
                        Value(row.Cell(6)), Value(row.Cell(7)), quantity));
                    continue;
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
        if (headers == ProductHeaders && sheet.Cell(1, headers.Length).IsEmpty())
            headers = sheet.Cell(1, headers.Length - 1).IsEmpty() ? headers[..^2] : headers[..^1];
        if (!Enumerable.Range(1, headers.Length).Select(index => Value(sheet.Cell(1, index))).SequenceEqual(headers))
        {
            issues.Add(new(name, 1, "Tiêu đề", "Tên hoặc thứ tự cột không khớp tệp mẫu."));
            yield break;
        }
        var data = sheet.CellsUsed().Where(cell => name != Products ||
            cell.Address.ColumnNumber is not (12 or 13 or 14 or 16 or 17)).ToArray();
        var outside = data.FirstOrDefault(x => x.Address.RowNumber > MaxRows + 1 || x.Address.ColumnNumber > headers.Length);
        if (outside is not null)
            issues.Add(new(name, outside.Address.RowNumber, outside.Address.ColumnLetter, "Ô nằm ngoài cấu trúc hoặc giới hạn 500 dòng của sheet."));
        bool Generated(IXLCell cell) => name == Products && IsMeasurementsFormula(cell, headers != CompactHeaders) ||
            name == Serials && cell.Address.ColumnNumber == 8 && cell.HasFormula &&
            string.Equals(cell.FormulaA1.Replace("'", ""), NameFormula(cell.Address.RowNumber), StringComparison.OrdinalIgnoreCase);
        foreach (var index in range.CellsUsed().Where(cell => !Generated(cell))
                     .Select(cell => cell.Address.RowNumber).Where(row => row > 1).Distinct().Order())
        {
            var row = sheet.Row(index);
            for (var column = 1; column <= headers.Length; column++)
            {
                var cell = row.Cell(column);
                var identity = name == Serials ? column is 1 or 2 : name == LegacySerials ? column is 1 or 3 or 4 : column == 1 || name == Products && column == 2;
                if (cell.HasFormula && !Generated(cell) ||
                    !cell.IsEmpty() && identity && cell.DataType != XLDataType.Text)
                    issues.Add(new(name, index, headers[column - 1], "Dùng văn bản cho mã và không dùng công thức."));
            }
            yield return row;
        }
    }

    private static string MeasurementsFormula(int row, bool hasImageColumn = true) =>
        $"IFERROR(VLOOKUP({(hasImageColumn ? "F" : "E")}{row},InventoryDriverMeasurements,2,FALSE),\"\")";

    private static bool IsMeasurementsFormula(IXLCell cell, bool hasImageColumn) => cell.Address.ColumnNumber == (hasImageColumn ? 7 : 6) && cell.HasFormula &&
        string.Equals(cell.FormulaA1, MeasurementsFormula(cell.Address.RowNumber, hasImageColumn), StringComparison.OrdinalIgnoreCase);

    private static string Key(IXLCell cell) => Value(cell)?.ToUpperInvariant() ?? "";
    private static string? Value(IXLCell cell, bool trim = true)
    {
        if (cell.IsEmpty() || cell.HasFormula) return null;
        var value = cell.GetString();
        return trim ? value.Trim().Normalize() : value;
    }
}

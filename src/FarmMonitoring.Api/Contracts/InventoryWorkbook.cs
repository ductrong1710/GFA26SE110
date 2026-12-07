using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Api.Contracts;

internal static class InventoryWorkbook
{
    private const string SheetName = "Nhập kho";
    private static readonly string[] LegacyHeaders = ["Hình ảnh", "Tên thiết bị", "Mã loại thiết bị (SKU)", "Chức năng đo",
        "Mã thiết bị", "Giá nhập (VNĐ)", "Mã lô", "Nhà cung cấp", "Ngày nhập", "Ghi chú"];
    private static readonly string[] PreviousHeaders = [.. LegacyHeaders[..4], "Thông số kỹ thuật", "Mã serial", .. LegacyHeaders[5..]];
    private static readonly string[] HardwareHeaders = [.. PreviousHeaders, "Driver cảm biến", "Profile board Sensor Gateway"];
    private static readonly string[] Headers = [.. HardwareHeaders, "FirmwareDriverId"];

    public static byte[] Template()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet(SheetName);
        for (var index = 0; index < Headers.Length; index++)
            sheet.Cell(1, index + 1).Value = Headers[index];
        sheet.Range(1, 1, 1, Headers.Length).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Column(3).Style.NumberFormat.Format = "@";
        sheet.Column(5).Style.NumberFormat.Format = "@";
        sheet.Column(5).Style.Alignment.WrapText = true;
        sheet.Column(6).Style.NumberFormat.Format = "@";
        sheet.Column(7).Style.NumberFormat.Format = "0";
        sheet.Column(10).Style.NumberFormat.Format = "yyyy-mm-dd";
        sheet.Columns(1, Headers.Length).Width = 20;
        sheet.Column(5).Width = 42;
        sheet.Columns(12, 13).Style.NumberFormat.Format = "@";
        sheet.Columns(12, 13).Width = 27;
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    public static (StockEntry[] Entries, StockImportRow[] Errors) Read(Stream input)
    {
        try
        {
            using (var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true))
                if (archive.Entries.Count > 100 || archive.Entries.Sum(entry => entry.Length) > 16 * 1024 * 1024 ||
                    archive.GetEntry("xl/vbaProject.bin") is not null)
                    throw new ValidationException("Tệp Excel vượt quá giới hạn hoặc chứa macro.");
            input.Position = 0;
            using var workbook = new XLWorkbook(input);
            if (workbook.Worksheets.Count != 1 || !workbook.TryGetWorksheet(SheetName, out var sheet))
                throw new ValidationException("Sheet Nhập kho hoặc tên cột không khớp tệp mẫu.");
            var columnCount = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
            var headers = Enumerable.Range(1, columnCount).Select(i => sheet.Cell(1, i).GetString()).ToArray();
            var legacy = LegacyHeaders.SequenceEqual(headers);
            var firmwareColumn = Headers.SequenceEqual(headers);
            var hardwareColumns = firmwareColumn || HardwareHeaders.SequenceEqual(headers);
            if (!legacy && !hardwareColumns && !PreviousHeaders.SequenceEqual(headers))
                throw new ValidationException("Sheet Nhập kho hoặc tên cột không khớp tệp mẫu.");
            var pictures = sheet.Pictures.ToLookup(picture => picture.TopLeftCell.Address.RowNumber);
            if (sheet.Pictures.Any(picture => picture.TopLeftCell.Address.ColumnNumber != 1 ||
                picture.TopLeftCell.Address.RowNumber < 2 || sheet.Cell(picture.TopLeftCell.Address.RowNumber, 3).IsEmpty()))
                throw new ValidationException("Đặt ảnh vào cột A cùng dòng có SKU.");
            var entries = new List<StockEntry>();
            var errors = new List<StockImportRow>();
            foreach (var row in sheet.RowsUsed().Skip(1))
            {
                if (entries.Count + errors.Count >= 500)
                    throw new ValidationException("Tệp Excel chỉ được có tối đa 500 dòng thiết bị.");
                var allCells = Enumerable.Range(1, columnCount).Select(row.Cell).ToArray();
                var cells = legacy ? allCells : allCells.Where((_, index) => index != 4).ToArray();
                if (allCells.Any(x => x.HasFormula) || !cells[0].IsEmpty() ||
                    new[] { cells[2], cells[4] }.Any(x => !x.IsEmpty() && x.DataType != XLDataType.Text))
                {
                    errors.Add(new(row.RowNumber(), null, "SKU và DeviceCode phải là văn bản. Không sử dụng công thức."));
                    continue;
                }
                var priceCell = cells[5];
                var dateCell = cells[8];
                decimal? price = null;
                DateOnly? date = null;
                if (!priceCell.IsEmpty())
                {
                    var valid = priceCell.DataType == XLDataType.Number ? priceCell.TryGetValue<decimal>(out var amount) :
                        decimal.TryParse(priceCell.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out amount);
                    if (!valid)
                    {
                        errors.Add(new(row.RowNumber(), null, "Giá nhập không hợp lệ."));
                        continue;
                    }
                    price = amount;
                }
                if (!dateCell.IsEmpty())
                {
                    if (dateCell.DataType == XLDataType.DateTime) date = DateOnly.FromDateTime(dateCell.GetDateTime());
                    else if (DateOnly.TryParseExact(dateCell.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                        date = parsed;
                    else
                    {
                        errors.Add(new(row.RowNumber(), null, "Ngày nhập phải có dạng yyyy-MM-dd."));
                        continue;
                    }
                }
                var rowPictures = pictures[row.RowNumber()].Select(picture =>
                {
                    var bytes = picture.ImageStream.ToArray();
                    return new EvidenceImageData(bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71 }) ? "image/png" : "image/jpeg",
                        Convert.ToBase64String(bytes));
                }).Distinct().ToArray();
                int? firmwareId = null;
                if (firmwareColumn && !allCells[13].IsEmpty())
                {
                    if (!int.TryParse(allCells[13].GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                    {
                        errors.Add(new(row.RowNumber(), null, "FirmwareDriverId phải là ID nguyên dương từ catalog đã phát hành."));
                        continue;
                    }
                    firmwareId = id;
                }
                if (rowPictures.Length > 1)
                {
                    errors.Add(new(row.RowNumber(), null, "Chỉ đặt một ảnh đại diện trên mỗi dòng."));
                    continue;
                }
                entries.Add(new(cells[2].GetString(), cells[4].GetString(), price, Optional(cells[6]), Optional(cells[7]),
                    date, Optional(cells[9]), row.RowNumber(), Optional(cells[1]),
                    Optional(cells[3])?.Split(';'), rowPictures.SingleOrDefault(), legacy ? null : Optional(allCells[4]),
                    hardwareColumns ? Optional(allCells[11]) : null, hardwareColumns ? Optional(allCells[12]) : null, firmwareId));
            }
            if (entries.Count + errors.Count == 0) throw new ValidationException("Tệp Excel chưa có thiết bị.");
            return (entries.ToArray(), errors.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or FormatException or
            System.Xml.XmlException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            throw new ValidationException("Không đọc được tệp Excel. Hãy dùng tệp mẫu .xlsx.");
        }
    }

    private static string? Optional(IXLCell cell) => cell.IsEmpty() ? null : cell.GetString();
}

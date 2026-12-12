using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace FarmMonitoring.Infrastructure;

public static partial class ElectronicRentalPdf
{
    public sealed record Table(string Name, string[] Headers, double[] Widths, string[][] Rows, bool KeepTogether = false, string? Note = null);
    private static readonly Lazy<XFont> Font = new(() =>
    {
        GlobalFontSettings.FontResolver = new VietnameseFontResolver();
        return new XFont("Rental", 10);
    });

    public static byte[] Generate(string title, string text, IReadOnlyList<Table>? tables = null)
    {
        using var document = new PdfDocument();
        document.Info.Title = title;
        var font = Font.Value;
        using var measurement = XGraphics.FromPdfPage(AddPage(document));
        var lines = Wrap(text.TrimEnd(), measurement, font).ToArray();
        var pages = lines.Chunk(46).ToArray();
        var headingFont = new XFont("Rental", 14);
        var accent = new XSolidBrush(XColor.FromArgb(22, 69, 52));
        var separator = new XPen(XColor.FromArgb(198, 214, 206), 0.8);
        for (var index = 0; index < pages.Length; index++)
        {
            var page = index == 0 ? document.Pages[0] : AddPage(document);
            using var gfx = index == 0 ? null : XGraphics.FromPdfPage(page);
            var drawing = gfx ?? measurement;
            drawing.DrawString(title, headingFont, accent, 46, 47);
            drawing.DrawLine(separator, 46, 58, 549, 58);
            for (var line = 0; line < pages[index].Length; line++)
            {
                var content = pages[index][line];
                var heading = content.Length > 0 && content.Any(char.IsLetter) && !content.Any(char.IsLower);
                drawing.DrawString(content, font, heading ? accent : XBrushes.Black, 46, 79 + line * 15);
            }
        }
        measurement.Dispose();
        DrawTables(document, tables ?? [], font, headingFont, accent, separator);
        for (var index = 0; index < document.PageCount; index++)
        {
            using var drawing = XGraphics.FromPdfPage(document.Pages[index], XGraphicsPdfPageOptions.Append);
            drawing.DrawLine(separator, 46, 787, 549, 787);
            drawing.DrawString($"Trang {index + 1}/{document.PageCount}", font, XBrushes.Black, 46, 804);
        }
        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }

    private static PdfPage AddPage(PdfDocument document)
    {
        var page = document.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        return page;
    }

    private static void DrawTables(PdfDocument document, IReadOnlyList<Table> tables, XFont font,
        XFont heading, XBrush ink, XPen border, Action<XGraphics>? drawHeader = null, Section? closing = null,
        double? appendAt = null)
    {
        if (tables.Count == 0) return;
        XGraphics? drawing = null;
        double y = 0;
        void NewPage()
        {
            drawing?.Dispose();
            drawing = XGraphics.FromPdfPage(AddPage(document));
            drawHeader?.Invoke(drawing);
            drawing.DrawString("PHỤ LỤC THIẾT BỊ VÀ CHI PHÍ", heading, ink, 46, drawHeader is null ? 47 : 76);
            y = drawHeader is null ? 66 : 91;
        }
        try
        {
            if (appendAt is double top)
            {
                drawing = XGraphics.FromPdfPage(document.Pages[document.PageCount - 1], XGraphicsPdfPageOptions.Append);
                drawing.DrawLine(border, 46, top, 549, top);
                drawing.DrawString("PHỤ LỤC THIẾT BỊ VÀ CHI PHÍ", heading, ink, 46, top + 22);
                y = top + 38;
            }
            else NewPage();
            foreach (var table in tables)
            {
                var lineHeight = table.KeepTogether ? 12 : 13;
                var padding = table.KeepTogether ? 5 : 8;
                var headers = table.Headers.Select((value, index) =>
                    Wrap(value, drawing!, font, table.Widths[index] - 10).ToArray()).ToArray();
                var headerLines = headers.Max(cell => cell.Length);
                var headerHeight = headerLines * lineHeight + padding;
                void DrawRow(string[][] cells, int start, int count, bool header)
                {
                    var x = 46d;
                    var height = count * lineHeight + padding;
                    for (var column = 0; column < cells.Length; column++)
                    {
                        var width = table.Widths[column];
                        drawing!.DrawRectangle(border, header ? XBrushes.Honeydew : XBrushes.White, x, y, width, height);
                        for (var line = 0; line < count && start + line < cells[column].Length; line++)
                            drawing.DrawString(cells[column][start + line], font, ink, x + 5, y + padding / 2d + 10 + line * lineHeight);
                        x += width;
                    }
                    y += height;
                }
                void StartTable(bool continued)
                {
                    foreach (var line in Wrap(table.Name + (continued ? " (tiếp theo)" : ""), drawing!, font))
                    {
                        drawing!.DrawString(line, font, ink, 46, y + 12);
                        y += 16;
                    }
                    DrawRow(headers, 0, headerLines, true);
                }
                var titleHeight = Wrap(table.Name, drawing!, font).Count() * 16;
                var minimumRowsHeight = table.KeepTogether
                    ? table.Rows.Sum(row => row.Select((value, index) => Wrap(value, drawing!, font,
                        table.Widths[index] - 10).Count()).Max() * lineHeight + padding)
                    : lineHeight + padding;
                var noteLines = table.Note is { } note ? Wrap(note, drawing!, font).ToArray() : [];
                var noteHeight = noteLines.Length == 0 ? 0 : 6 + noteLines.Length * 14;
                if (y + titleHeight + headerHeight + minimumRowsHeight + noteHeight > 769) NewPage();
                StartTable(false);
                foreach (var row in table.Rows)
                {
                    var cells = row.Select((value, index) =>
                        Wrap(value, drawing!, font, table.Widths[index] - 10).ToArray()).ToArray();
                    var lineCount = cells.Max(cell => cell.Length);
                    var fullRowHeight = lineCount * lineHeight + padding;
                    if (y + fullRowHeight > 769 && fullRowHeight <= 640)
                    {
                        NewPage();
                        StartTable(true);
                    }
                    for (var start = 0; start < lineCount;)
                    {
                        var capacity = (int)((769 - y - padding) / lineHeight);
                        if (capacity <= 0)
                        {
                            NewPage();
                            StartTable(true);
                            continue;
                        }
                        var count = Math.Min(capacity, lineCount - start);
                        DrawRow(cells, start, count, false);
                        start += count;
                    }
                }
                if (noteLines.Length > 0) y += 6;
                foreach (var line in noteLines)
                {
                    drawing!.DrawString(line, font, XBrushes.Black, 46, y + 10);
                    y += 14;
                }
                y += 15;
            }
            if (closing is not null)
            {
                var lines = Wrap(closing.Body, drawing!, font).ToArray();
                if (y + 33 + lines.Length * 15 > 769) NewPage();
                drawing!.DrawLine(border, 46, y + 2, 549, y + 2);
                drawing.DrawString(closing.Heading, heading, ink, 46, y + 22);
                foreach (var line in lines)
                {
                    y += 15;
                    drawing.DrawString(line, font, XBrushes.Black, 46, y + 27);
                }
            }
        }
        finally { drawing?.Dispose(); }
    }

    private static IEnumerable<string> Wrap(string text, XGraphics gfx, XFont font, double width = 500)
    {
        foreach (var paragraph in text.Normalize(NormalizationForm.FormC).Replace("\r", "").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (gfx.MeasureString(candidate, font).Width <= width) { line = candidate; continue; }
                if (line.Length > 0) yield return line;
                line = "";
                foreach (var character in word.EnumerateRunes())
                {
                    var next = line + character;
                    if (gfx.MeasureString(next, font).Width > width) { yield return line; line = ""; }
                    line += character;
                }
            }
            yield return line;
        }
    }

    private sealed class VietnameseFontResolver : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new(bold ? "rental-bold" : "rental-regular");
        public byte[] GetFont(string faceName)
        {
            var bold = faceName == "rental-bold";
            return File.ReadAllBytes(OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), bold ? "arialbd.ttf" : "arial.ttf")
                : bold ? "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf" : "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf");
        }
    }
}

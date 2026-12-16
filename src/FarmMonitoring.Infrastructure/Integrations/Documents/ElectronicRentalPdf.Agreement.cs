using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace FarmMonitoring.Infrastructure;

public static partial class ElectronicRentalPdf
{
    public const string DemonstrationNotice = "TÀI LIỆU MÔ PHỎNG · SMARTFARM";
    internal static string DemonstrationPrefix(string content) =>
        content.StartsWith(DemonstrationNotice, StringComparison.Ordinal) ? DemonstrationNotice + "\n\n" : "";

    public sealed record Section(string Heading, string Body);

    public static byte[] GenerateAgreement(string number, int version, int termsVersion, bool demonstration, IReadOnlyList<Section> sections,
        IReadOnlyList<Table> tables, Section confirmation)
    {
        const double left = 46;
        const double right = 549;
        const double bottom = 757;
        using var document = new PdfDocument();
        document.Info.Title = $"Hợp đồng thuê thiết bị và cung cấp dịch vụ SmartFarm {number}";
        var font = Font.Value;
        var title = new XFont("Rental", 21, XFontStyleEx.Bold);
        var heading = new XFont("Rental", 11, XFontStyleEx.Bold);
        var tag = new XFont("Rental", 9, XFontStyleEx.Bold);
        var accent = new XSolidBrush(XColor.FromArgb(22, 69, 52));
        var muted = new XSolidBrush(XColor.FromArgb(80, 92, 87));
        var border = new XPen(XColor.FromArgb(181, 201, 191), 0.7);
        XGraphics? drawing = null;
        double y = 70;
        void Header(XGraphics page)
        {
            page.DrawString($"SMARTFARM  /  {number}", tag, accent, left, 37);
            if (demonstration)
                page.DrawString("TÀI LIỆU MÔ PHỎNG", tag, accent, right - page.MeasureString("TÀI LIỆU MÔ PHỎNG", tag).Width, 37);
            page.DrawLine(border, left, 47, right, 47);
        }
        void NewPage()
        {
            drawing?.Dispose();
            drawing = XGraphics.FromPdfPage(AddPage(document));
            Header(drawing);
            y = 70;
        }

        try
        {
            NewPage();
            drawing!.DrawString("HỢP ĐỒNG THUÊ THIẾT BỊ", title, accent, left, 87);
            drawing.DrawString("VÀ CUNG CẤP DỊCH VỤ", title, accent, left, 115);
            drawing.DrawString($"Số hợp đồng {number}  ·  Bản phát hành {version}  ·  Phiên bản điều khoản #{termsVersion}",
                font, muted, left, 137);
            drawing.DrawLine(border, left, 150, right, 150);
            y = 174;
            foreach (var section in sections)
            {
                var titles = Wrap(section.Heading, drawing, heading).ToArray();
                var paragraphs = section.Body.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var firstLines = paragraphs.Length == 0 ? 0 : Wrap(paragraphs[0], drawing, font).Count();
                if (y + titles.Length * 15 + Math.Min(firstLines, 38) * 14 + 18 > bottom) NewPage();
                foreach (var line in titles)
                {
                    if (y > bottom) NewPage();
                    drawing!.DrawString(line, heading, accent, left, y);
                    y += 15;
                }
                y += 3;
                foreach (var paragraph in paragraphs)
                {
                    var lines = Wrap(paragraph, drawing!, font).ToArray();
                    if (y + lines.Length * 14 > bottom && lines.Length * 14 <= bottom - 70) NewPage();
                    foreach (var line in lines)
                    {
                        if (y > bottom) NewPage();
                        drawing!.DrawString(line, font, XBrushes.Black, left, y);
                        y += 14;
                    }
                    y += 4;
                }
                y += 10;
            }
        }
        finally { drawing?.Dispose(); }

        DrawTables(document, tables, font, heading, accent, border, Header, confirmation, appendAt: y <= 430 ? y : null);
        for (var index = 0; index < document.PageCount; index++)
        {
            using var page = XGraphics.FromPdfPage(document.Pages[index], XGraphicsPdfPageOptions.Append);
            page.DrawLine(border, left, 787, right, 787);
            page.DrawString(number, tag, muted, left, 803);
            var count = $"Trang {index + 1}/{document.PageCount}";
            page.DrawString(count, font, muted, right - page.MeasureString(count, font).Width, 803);
        }
        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }
}

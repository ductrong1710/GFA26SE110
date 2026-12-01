using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace FarmMonitoring.Infrastructure;

public static class ElectronicRentalPdf
{
    private static readonly Lazy<XFont> Font = new(() =>
    {
        GlobalFontSettings.FontResolver = new VietnameseFontResolver();
        return new XFont("Rental", 10);
    });

    public static byte[] Generate(string title, string text)
    {
        using var document = new PdfDocument();
        document.Info.Title = title;
        var font = Font.Value;
        using var measurement = XGraphics.FromPdfPage(AddPage(document));
        var lines = Wrap(title + "\n\n" + text, measurement, font).ToArray();
        var pages = lines.Chunk(48).ToArray();
        for (var index = 0; index < pages.Length; index++)
        {
            var page = index == 0 ? document.Pages[0] : AddPage(document);
            using var gfx = index == 0 ? null : XGraphics.FromPdfPage(page);
            var drawing = gfx ?? measurement;
            for (var line = 0; line < pages[index].Length; line++)
                drawing.DrawString(pages[index][line], font, XBrushes.Black, 46, 48 + line * 15);
            drawing.DrawString($"Trang {index + 1}/{pages.Length}", font, XBrushes.Black, 46, 804);
        }
        measurement.Dispose();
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

    private static IEnumerable<string> Wrap(string text, XGraphics gfx, XFont font)
    {
        foreach (var paragraph in text.Normalize(NormalizationForm.FormC).Replace("\r", "").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (gfx.MeasureString(candidate, font).Width <= 500) { line = candidate; continue; }
                if (line.Length > 0) yield return line;
                line = "";
                foreach (var character in word.EnumerateRunes())
                {
                    var next = line + character;
                    if (gfx.MeasureString(next, font).Width > 500) { yield return line; line = ""; }
                    line += character;
                }
            }
            yield return line;
        }
    }

    private sealed class VietnameseFontResolver : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new("rental-regular");
        public byte[] GetFont(string faceName) => File.ReadAllBytes(OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf")
            : "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf");
    }
}

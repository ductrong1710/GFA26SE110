using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using FarmMonitoring.Application.Features.Rentals;
using FluentValidation;

namespace FarmMonitoring.Infrastructure;

internal static partial class RentalTemplateDocx
{
    internal const int MaxBytes = 2 * 1024 * 1024;
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static async Task<(RentalTemplateData Content, string SourceSha256)> ReadAsync(string fileName, Stream source, CancellationToken ct)
    {
        if (!string.Equals(Path.GetExtension(fileName), ".docx", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("Chỉ chấp nhận tệp Word .docx.");
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        int read;
        while ((read = await source.ReadAsync(chunk, ct)) != 0)
        {
            if (buffer.Length + read > MaxBytes) throw new ValidationException("Tệp Word vượt quá 2 MB.");
            buffer.Write(chunk, 0, read);
        }
        buffer.Position = 0;
        try
        {
            using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
            var content = Parse(ReadDocument(zip, ct));
            return (content, Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length))));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or XmlException or NotSupportedException or OverflowException)
        {
            throw new ValidationException("Không đọc được tệp Word. Hãy kiểm tra tệp có bị hỏng hoặc được đặt mật khẩu.");
        }
    }

    private static ValidationException Unsupported() =>
        new("Cấu trúc Word không được hỗ trợ. Hãy dùng mẫu SmartFarm, bỏ các thay đổi chưa duyệt, nội dung nhúng và vùng văn bản ngoài mẫu.");

    private static XDocument ReadDocument(ZipArchive zip, CancellationToken ct)
    {
        const long expandedLimit = 12 * 1024 * 1024;
        if (zip.Entries.Count > 128) throw Unsupported();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = expandedLimit;
        XDocument? main = null;
        bool contentType = false, relationship = false;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = entry.FullName;
            if (!names.Add(name) || name.Contains("..", StringComparison.Ordinal) || name.Contains('\\') ||
                entry.Length > remaining) throw Unsupported();
            remaining -= entry.Length;
            if (name.EndsWith('/') || name == "docProps/thumbnail.jpeg") continue;
            if (!name.EndsWith(".xml", StringComparison.Ordinal) && !name.EndsWith(".rels", StringComparison.Ordinal))
                throw Unsupported();
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
                { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = expandedLimit });
            var xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            if (xml.Root is null) throw Unsupported();
            if (name == "[Content_Types].xml")
            {
                XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
                var overrides = xml.Root.Elements(types + "Override").Where(e => (string?)e.Attribute("PartName") == "/word/document.xml");
                var defaults = xml.Root.Elements(types + "Default").Where(e => (string?)e.Attribute("Extension") == "xml");
                var candidates = (overrides.Any() ? overrides : defaults).ToArray();
                contentType = candidates.Length == 1 && (string?)candidates[0].Attribute("ContentType") ==
                    "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
            }
            else if (name == "_rels/.rels")
                relationship = xml.Root.Elements().Any(e => (string?)e.Attribute("Target") is "word/document.xml" or "/word/document.xml" &&
                    (string?)e.Attribute("Type") == "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument");
            else if (name == "word/document.xml") main = xml;
            else if (xml.Descendants(W + "sdt").Any() || xml.Descendants(W + "t").Any(t => !string.IsNullOrWhiteSpace(t.Value)))
                throw Unsupported();
            if (name.EndsWith(".rels", StringComparison.Ordinal) && xml.Root.Elements().Any(e =>
                    (string?)e.Attribute("TargetMode") == "External" &&
                    (string?)e.Attribute("Type") != "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"))
                throw Unsupported();
        }
        return main?.Root?.Name == W + "document" && contentType && relationship ? main : throw Unsupported();
    }

    private static RentalTemplateData Parse(XDocument xml)
    {
        if (xml.Root!.Elements().ToArray() is not [var body] || body.Name != W + "body" ||
            xml.Descendants(W + "t").Any(t => t.Parent?.Name != W + "r" || t.HasElements))
            throw Unsupported();
        // Do not silently drop text from a malformed control or an unsupported story.
        if (xml.DescendantNodes().OfType<XText>().Any(t => t.Parent?.Name != W + "t" &&
                !string.IsNullOrWhiteSpace(t.Value))) throw Unsupported();
        var fields = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var control in xml.Descendants(W + "sdt"))
        {
            if (control.Elements().Any(e => e.Name != W + "sdtPr" && e.Name != W + "sdtEndPr" && e.Name != W + "sdtContent"))
                throw Unsupported();
            var tags = control.Elements(W + "sdtPr").Elements(W + "tag").ToArray();
            if (tags.Length != 1 || tags[0].Attribute(W + "val")?.Value is not string tag ||
                tag != TermsTag && !Fields.Any(f => f.Tag == tag)) throw Unsupported();
            if (!fields.TryAdd(tag, control)) throw new ValidationException($"Trùng trường {tag} trong mẫu Word.");
        }
        foreach (var tag in Fields.Select(f => f.Tag).Append(TermsTag))
            if (!fields.ContainsKey(tag)) throw new ValidationException($"Thiếu trường {tag} trong mẫu Word.");
        if (xml.Descendants(W + "tag").Count() != fields.Count ||
            xml.Descendants().Any(e => e.Name.Namespace == W && e.Name.LocalName is
                "ins" or "del" or "moveTo" or "moveFrom" or "drawing" or "object" or "pict" or "altChunk" or
                "fldChar" or "fldSimple" or "numPr" or "dataBinding" or "showingPlcHdr" or "vanish")) throw Unsupported();

        var values = new Dictionary<string, string>();
        foreach (var (tag, label) in Fields)
        {
            var control = fields[tag];
            if (control.Parent?.Name != W + "p" || control.Parent.Parent != body ||
                TextOf(control.Parent, control).Trim() != label) throw Unsupported();
            values[tag] = TextOf(Content(control)).Trim();
            if (values[tag].Contains(EmptyField, StringComparison.Ordinal))
                throw new ValidationException($"Hãy thay {EmptyField} bằng {label.ToLowerInvariant()}.");
            if (values[tag].Contains('\n')) throw new ValidationException($"Trường {label} chỉ nhận một dòng.");
        }
        var termsControl = fields[TermsTag];
        if (termsControl.Parent != body) throw Unsupported();
        var paragraphs = Content(termsControl).Elements().Where(e => !Marker(e)).ToArray();
        if (paragraphs.Any(p => p.Name != W + "p")) throw Unsupported();
        var terms = BusinessTerms(string.Join("\n", paragraphs.Select(p => TextOf(p))));
        if (terms.Length > 32000) throw new ValidationException("Nội dung điều khoản tối đa 32.000 ký tự.");
        foreach (var element in body.Elements())
        {
            if (element == termsControl || element.Name == W + "sectPr" || Marker(element)) continue;
            if (element.Name != W + "p") throw Unsupported();
            if (element.Elements(W + "sdt").Any()) continue;
            if (TextOf(element).Trim() is not ("" or Title or CompanyHeading or RateHeading or TermsHeading))
                throw Unsupported();
        }
        var rate = values[RateTag];
        if (!Regex.IsMatch(rate, @"\A[0-9]{1,3}(?:[.,][0-9]{1,2})?[ \u00a0]*%\z") ||
            !decimal.TryParse(rate[..^1].Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var percent) || percent is < 0.01m or > 100m)
            throw new ValidationException("Tỷ lệ đặt cọc phải từ 0,01% đến 100%, có ký hiệu % và tối đa hai chữ số thập phân.");
        return new(values["sf_company"], values["sf_address"], values["sf_tax_id"], values["sf_representative"],
            values["sf_contact"], terms, (int)(percent * 100), RentalTermsContent.HasForfeiture(terms));
    }

    private static XElement Content(XElement control) =>
        control.Elements(W + "sdtContent").ToArray() is [var content] ? content : throw Unsupported();

    private static bool Marker(XElement e) => e.Name.Namespace == W &&
        e.Name.LocalName is "bookmarkStart" or "bookmarkEnd" or "proofErr" or "lastRenderedPageBreak";

    // Word splits visible text into runs when formatting changes. Only explicit line breaks add newlines.
    private static string TextOf(XElement parent, XElement? skip = null)
    {
        var result = new StringBuilder();
        foreach (var e in parent.Elements())
        {
            if (e == skip || Marker(e)) continue;
            if (e.Name.Namespace != W) throw Unsupported();
            switch (e.Name.LocalName)
            {
                case "pPr": case "rPr": break;
                case "r" when parent.Name != W + "r":
                case "hyperlink" when parent.Name == W + "p" || parent.Name == W + "sdtContent":
                    result.Append(TextOf(e)); break;
                case "t": result.Append(e.Value); break;
                case "tab": result.Append('\t'); break;
                case "br" when (string?)e.Attribute(W + "type") is null or "textWrapping":
                case "cr": result.Append('\n'); break;
                case "noBreakHyphen": result.Append('\u2011'); break;
                case "softHyphen": result.Append('\u00ad'); break;
                default: throw Unsupported();
            }
        }
        return result.ToString();
    }
}

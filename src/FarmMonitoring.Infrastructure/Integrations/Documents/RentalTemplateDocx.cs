using System.Globalization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace FarmMonitoring.Infrastructure;

public sealed record RentalTemplateData(string Company, string Address, string TaxId, string Representative,
    string Contact, string Terms, int RateBps, bool NonPaymentForfeiture)
{
    internal string[] ChangesFrom(RentalTemplateData current)
    {
        var fields = new List<string>();
        if (Company != current.Company) fields.Add("company");
        if (Address != current.Address) fields.Add("address");
        if (TaxId != current.TaxId) fields.Add("taxId");
        if (Representative != current.Representative) fields.Add("representative");
        if (Contact != current.Contact) fields.Add("contact");
        if (RateBps != current.RateBps) fields.Add("rateBps");
        if (RentalTemplateDocx.BusinessTerms(Terms).Trim() != RentalTemplateDocx.BusinessTerms(current.Terms).Trim())
            fields.Add("terms");
        return fields.ToArray();
    }
}

internal static partial class RentalTemplateDocx
{
    private const string Title = "Mẫu hợp đồng SmartFarm";
    private const string CompanyHeading = "I. Thông tin doanh nghiệp";
    private const string RateHeading = "II. Tỷ lệ tiền đặt cọc";
    private const string TermsHeading = "III. Nội dung điều khoản hợp đồng";
    internal const string EmptyField = "[Nhập thông tin]";
    private const string TermsTag = "sf_terms";
    private const string RateTag = "sf_deposit_rate";
    private static readonly (string Tag, string Label)[] Fields =
    [
        ("sf_company", "Tên doanh nghiệp"),
        ("sf_address", "Địa chỉ đăng ký"),
        ("sf_tax_id", "Mã số thuế"),
        ("sf_representative", "Đại diện và chức vụ"),
        ("sf_contact", "Thông tin liên hệ"),
        (RateTag, "Tỷ lệ đặt cọc")
    ];

    // Only standalone metadata in the preamble is disposable. Never read a version number from Word.
    [GeneratedRegex(@"^Phiên\s+bản\s+điều\s+khoản\s*:?\s*V?\s*[0-9]+(?:\.[0-9]+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LegacyVersionLine();

    [GeneratedRegex(@"^(?:#{1,6}\s+)?Điều\s+[0-9]+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArticleStart();

    internal static string BusinessTerms(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim().Normalize();
            if (ArticleStart().IsMatch(line)) break;
            if (!LegacyVersionLine().IsMatch(line)) continue;
            lines.RemoveAt(i);
            // Keep a single existing separator if a label was inserted directly after the title.
            if (i < lines.Count && string.IsNullOrWhiteSpace(lines[i]) &&
                (i == 0 || string.IsNullOrWhiteSpace(lines[i - 1]) ||
                 i + 1 < lines.Count && string.IsNullOrWhiteSpace(lines[i + 1])))
                lines.RemoveAt(i);
            i--;
        }
        return string.Join('\n', lines);
    }

    public static byte[] Write(RentalTemplateData data)
    {
        using var buffer = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(buffer, WordprocessingDocumentType.Document))
        {
            var part = doc.AddMainDocumentPart();
            var body = new Body();
            part.Document = new Document(body);
            part.AddNewPart<StyleDefinitionsPart>().Styles = new Styles(
                StyleFor("Normal", "Normal", 24, 0, 60),
                StyleFor("Title", "Title", 38, 0, 160, bold: true, centered: true),
                StyleFor("Heading1", "heading 1", 30, 220, 140, bold: true),
                StyleFor("Heading2", "heading 2", 26, 140, 80, bold: true),
                StyleFor("Gap", "Khoảng cách", 5, 0, 0));

            body.Append(ParagraphFor(Title, "Title"), ParagraphFor(CompanyHeading, "Heading1"));
            string[] values = [data.Company, data.Address, data.TaxId, data.Representative, data.Contact,
                (data.RateBps / 100m).ToString("0.##", CultureInfo.GetCultureInfo("vi-VN")) + "%"];
            for (var i = 0; i < Fields.Length; i++)
            {
                var (tag, label) = Fields[i];
                if (tag == RateTag) body.Append(ParagraphFor(RateHeading, "Heading1"));
                var props = Properties(i + 1, tag, label);
                props.Append(new SdtContentText());
                body.Append(new Paragraph(
                    new ParagraphProperties(new Tabs(new TabStop { Val = TabStopValues.Left, Position = 2780 }),
                        new SpacingBetweenLines { After = "110" }, new Indentation { Left = "2780", Hanging = "2780" }),
                    new Run(new RunProperties(new Bold()), new Text(label), new TabChar()),
                    new SdtRun(props, new SdtContentRun(TextRun(values[i])))));
            }

            body.Append(ParagraphFor(TermsHeading, "Heading1"));
            var clauses = new SdtContentBlock();
            foreach (var line in BusinessTerms(data.Terms).Split('\n'))
            {
                var heading = line.TrimStart(' ', '\t', '#').StartsWith("Điều ", StringComparison.OrdinalIgnoreCase);
                clauses.Append(ParagraphFor(line, line.Length == 0 ? "Gap" : heading ? "Heading2" : "Normal"));
            }
            body.Append(new SdtBlock(Properties(Fields.Length + 1, TermsTag, "Điều khoản hợp đồng"), clauses));
            body.Append(new SectionProperties(new PageSize { Width = 11906U, Height = 16838U },
                new PageMargin { Top = 1260, Bottom = 1260, Left = 1440U, Right = 1260U,
                    Header = 600U, Footer = 600U, Gutter = 0U }));
        }
        return buffer.ToArray();
    }

    private static SdtProperties Properties(int id, string tag, string alias) =>
        new(new SdtAlias { Val = alias }, new DocumentFormat.OpenXml.Wordprocessing.Lock { Val = LockingValues.SdtLocked },
            new SdtId { Val = id }, new Tag { Val = tag });

    private static Run TextRun(string value) => new(new Text(value) { Space = SpaceProcessingModeValues.Preserve });

    private static Paragraph ParagraphFor(string text, string style) =>
        new(new ParagraphProperties(new ParagraphStyleId { Val = style }), TextRun(text));

    private static Style StyleFor(string id, string name, int size, int before, int after, bool bold = false, bool centered = false)
    {
        var paragraph = new StyleParagraphProperties();
        if (bold || id == "Gap") paragraph.Append(new KeepNext(), new KeepLines());
        paragraph.Append(new WidowControl(), new SpacingBetweenLines
        {
            Before = before.ToString(CultureInfo.InvariantCulture), After = after.ToString(CultureInfo.InvariantCulture),
            Line = id == "Gap" ? "50" : "264", LineRule = id == "Gap" ? LineSpacingRuleValues.Exact : LineSpacingRuleValues.Auto
        });
        if (centered) paragraph.Append(new Justification { Val = JustificationValues.Center });
        if (id.StartsWith("Heading", StringComparison.Ordinal))
            paragraph.Append(new OutlineLevel { Val = id == "Heading1" ? 0 : 1 });
        var font = new StyleRunProperties(new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman",
            EastAsia = "Times New Roman", ComplexScript = "Times New Roman" });
        if (bold) font.Append(new Bold());
        font.Append(new FontSize { Val = size.ToString(CultureInfo.InvariantCulture) }, new Languages { Val = "vi-VN" });
        return new Style(new StyleName { Val = name }, paragraph, font)
            { Type = StyleValues.Paragraph, StyleId = id, Default = id == "Normal" };
    }
}

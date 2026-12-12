using System.Text;
using System.Text.RegularExpressions;

namespace FarmMonitoring.Application.Features.Rentals;

public static partial class RentalTermsContent
{
    public const string ReviewMessage = "Điều khoản hợp đồng cần quản trị viên cập nhật để áp dụng cho hồ sơ thuê mới.";

    public static bool RequiresReview(string terms) => RetiredClause().IsMatch(terms.Normalize(NormalizationForm.FormKC));

    public const string Version3Header = "Phiên bản điều khoản V3.0";

    public sealed record Article(string Title, string Body);
    public sealed record Version3(string Introduction, IReadOnlyList<Article> Articles);

    public static string NormalizeSubmittedVersion3(string terms)
    {
        var marker = MarkdownVersionMarker().Match(terms);
        if (marker.Success && terms[..marker.Index].Count(character => character == '\n') < 4)
            terms = terms[..marker.Index] + Version3Header + terms[(marker.Index + marker.Length)..];
        return MarkdownArticlePrefix().Replace(terms, "");
    }

    [GeneratedRegex(@"^[ \t]*(?:\*\*[ \t]*)?Phiên bản[ \t]*:[ \t]*V3\.0(?:[ \t]*\*\*)?[ \t]*(?=\r?$)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownVersionMarker();

    [GeneratedRegex(@"^[ \t]*#{1,6}[ \t]+(?=Điều[ \t]+[0-9]+\.[ \t]+\S)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownArticlePrefix();

    public static Version3? ReadVersion3(string terms)
    {
        var content = terms.Normalize(NormalizationForm.FormC).ReplaceLineEndings("\n");
        if (!content.Split('\n', 4).Any(line => line.Trim() == Version3Header) ||
            RequiresReview(content) || InternalTerms().IsMatch(content))
            return null;
        var headings = ArticleHeading().Matches(content);
        if (headings.Count != 19) return null;
        var articles = new List<Article>(headings.Count);
        for (var index = 0; index < headings.Count; index++)
        {
            var heading = headings[index];
            if (heading.Groups[1].Value != (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
                return null;
            var start = heading.Index + heading.Length;
            var end = index + 1 < headings.Count ? headings[index + 1].Index : content.Length;
            var body = content[start..end].Trim();
            if (body.Length == 0 || index == 3 && body.Contains('%')) return null;
            articles.Add(new(heading.Value.Trim(), body));
        }
        var introduction = content[..headings[0].Index].Split('\n')
            .SkipWhile(line => line.Trim() != Version3Header).Skip(1);
        return new(string.Join('\n', introduction).Trim(), articles);
    }

    [GeneratedRegex(@"^[ \t]*Điều[ \t]+([0-9]+)\.[ \t]+[^\n]+", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArticleHeading();

    [GeneratedRegex(@"\b(backend|frontend|admin|api|mf01)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InternalTerms();

    [GeneratedRegex(@"\bcrop[\s_\p{Pd}]*flex\b|\bthanh toán\s+(?:30|70)\s*%\s*(?:tổng\s+)?giá trị thuê thiết bị\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RetiredClause();
}

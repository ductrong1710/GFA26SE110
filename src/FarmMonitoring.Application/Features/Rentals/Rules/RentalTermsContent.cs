using System.Text;
using System.Text.RegularExpressions;

namespace FarmMonitoring.Application.Features.Rentals;

public static partial class RentalTermsContent
{
    public const string ReviewMessage = "Điều khoản hợp đồng cần quản trị viên cập nhật để áp dụng cho hồ sơ thuê mới.";

    public static bool RequiresReview(string terms) => RetiredClause().IsMatch(terms.Normalize(NormalizationForm.FormKC));

    public sealed record Article(string Title, string Body);
    public sealed record AgreementTerms(string Introduction, IReadOnlyList<Article> Articles);

    public static AgreementTerms? ReadForPublication(string terms)
    {
        var content = terms.Normalize(NormalizationForm.FormC).ReplaceLineEndings("\n");
        if (RequiresReview(content) || InternalTerms().IsMatch(content) || FixedPaymentRate().IsMatch(content))
            return null;
        var headings = ArticleHeading().Matches(content);
        if (headings.Count == 0) return null;
        var articles = new List<Article>(headings.Count);
        for (var index = 0; index < headings.Count; index++)
        {
            var heading = headings[index];
            if (heading.Groups["number"].Value != (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
                return null;
            var start = heading.Index + heading.Length;
            var end = index + 1 < headings.Count ? headings[index + 1].Index : content.Length;
            var body = content[start..end].Trim();
            if (body.Length == 0) return null;
            articles.Add(new(heading.Groups["heading"].Value.TrimEnd(), body));
        }
        return new(content[..headings[0].Index].Trim(), articles);
    }

    [GeneratedRegex(@"^[ \t]*(?:#{1,6}[ \t]+)?(?<heading>Điều[ \t]+(?<number>[0-9]+)\.[ \t]+\S[^\n]*)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArticleHeading();

    [GeneratedRegex(@"\b(?:tiền\s+(?:đặt\s+cọc|thuê)|(?:tỷ\s+lệ\s+)?đặt\s+cọc|thanh\s+toán\s+(?:đợt\s+[12]|phần\s+còn\s+lại))[ \t]*(?:[:=]|là|bằng)?[ \t]*[0-9]+(?:[,.][0-9]+)?[ \t]*%",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FixedPaymentRate();

    [GeneratedRegex(@"\b(backend|frontend|admin|api|mf01)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InternalTerms();

    [GeneratedRegex(@"\bcrop[\s_\p{Pd}]*flex\b|\bthanh toán\s+(?:30|70)\s*%\s*(?:tổng\s+)?giá trị thuê thiết bị\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RetiredClause();
}

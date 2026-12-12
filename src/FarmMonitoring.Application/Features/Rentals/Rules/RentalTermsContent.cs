using System.Text;
using System.Text.RegularExpressions;

namespace FarmMonitoring.Application.Features.Rentals;

public static partial class RentalTermsContent
{
    public const string ReviewMessage = "Điều khoản hợp đồng cần quản trị viên cập nhật để áp dụng cho hồ sơ thuê mới.";

    public static bool RequiresReview(string terms) => RetiredClause().IsMatch(terms.Normalize(NormalizationForm.FormKC));

    [GeneratedRegex(@"\bcrop[\s_\p{Pd}]*flex\b|\bthanh toán\s+(?:30|70)\s*%\s*(?:tổng\s+)?giá trị thuê thiết bị\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RetiredClause();
}

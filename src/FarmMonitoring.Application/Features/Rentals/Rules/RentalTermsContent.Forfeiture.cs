using System.Text;
using System.Text.RegularExpressions;

namespace FarmMonitoring.Application.Features.Rentals;

public static partial class RentalTermsContent
{
    // Compare complete provisions, never a keyword or a substring of a qualified sentence.
    private const string DefaultRule = "nếu bên thuê không hoàn tất thanh toán đợt 2 và hợp đồng bị hủy theo thỏa thuận này tiền cọc đã thanh toán không được hoàn lại";
    private const string EquivalentRule = "trường hợp bên b không hoàn thành nghĩa vụ thanh toán đợt thứ hai đúng hạn và hợp đồng bị hủy theo thỏa thuận bên a được giữ lại khoản tiền đặt cọc đã thanh toán";
    private const string LegacyRule = "nếu bên thuê không hoàn tất thanh toán đợt 2 và hợp đồng bị hủy theo thỏa thuận này tiền cọc và phí cropflex đã thanh toán không được hoàn lại quyền lợi cropflex không được kích hoạt";
    private const string Reconciliation = " bên a chỉ xử lý hủy sau khi hết hạn thanh toán và đã đối soát xác nhận chưa thu khoản còn lại";

    public static bool HasForfeiture(string text, bool requireLegacyFee = false)
    {
        var found = false;
        var lines = text.Normalize(NormalizationForm.FormC).ReplaceLineEndings("\n").Split('\n')
            .Select(raw => Separators().Replace(ClauseNumber().Replace(raw.Trim(), "").ToLowerInvariant(), " ").Trim())
            .Where(line => line.Length > 0).ToArray();
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            // A wrapped provision must still match in full, including its final line.
            while (index + 1 < lines.Length && (DefaultRule.StartsWith(line + " ", StringComparison.Ordinal) ||
                EquivalentRule.StartsWith(line + " ", StringComparison.Ordinal) || LegacyRule.StartsWith(line + " ", StringComparison.Ordinal)))
                line += " " + lines[++index];
            if (line.EndsWith(Reconciliation, StringComparison.Ordinal))
                line = line[..^Reconciliation.Length];
            if (requireLegacyFee ? line == LegacyRule : line is DefaultRule or EquivalentRule)
            {
                if (found) return false;
                found = true;
                continue;
            }
            // These describe amounts and renewal only. Other deposit provisions need human review.
            if (line is "toàn bộ thiết bị cho thuê thuộc quyền sở hữu của bên a trừ trường hợp có thỏa thuận khác bằng văn bản"
                or "tiền đặt cọc trong khoản thanh toán đợt đầu áp dụng tỷ lệ và số tiền ghi trong phương án thuê được các bên chấp thuận"
                or "tỷ lệ đặt cọc số tiền đặt cọc và khoản thanh toán còn lại được xác định theo từng hợp đồng cụ thể trường hợp có sự khác biệt giữa tỷ lệ tham khảo và bảng tiến độ thanh toán đã xác nhận các bên áp dụng số liệu tại bảng tiến độ thanh toán của hợp đồng"
                or "việc gia hạn kỳ thuê hiện có không làm phát sinh khoản đặt cọc mới chi phí cho phạm vi thuê bổ sung được ghi riêng trong thỏa thuận tương ứng")
                continue;
            if (ConflictingContext().IsMatch(line)) return false;
        }
        return found;
    }

    [GeneratedRegex(@"^\d+(?:\.\d+)*[.)]\s*")]
    private static partial Regex ClauseNumber();

    [GeneratedRegex(@"[\s\p{P}]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"\b(?:cọc|hoàn (?:lại|tiền|trả)|trả lại tiền|giữ lại|ngoại lệ|ngoại trừ|trừ khi|trừ trường hợp|không thực hiện (?:điều|khoản|quy định)|không áp dụng(?! đối với trường hợp hư hỏng)|không được áp dụng|miễn áp dụng|không ràng buộc|hủy bỏ quy định|loại trừ|không$|không có hiệu lực|vô hiệu|bãi bỏ|ví dụ|minh họa|giả sử|không đồng ý|không chấp nhận|không có giá trị|không còn hiệu lực)\b")]
    private static partial Regex ConflictingContext();
}

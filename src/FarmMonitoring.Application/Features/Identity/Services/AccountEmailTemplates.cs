using System.Globalization;
using System.Net;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;

namespace FarmMonitoring.Application.Features.Auth;

public static class AccountEmailTemplates
{
    public const string SetupSubject = "Chào mừng bạn đến với SmartFarm";
    public const string RecoverySubject = "Mã khôi phục mật khẩu SmartFarm";
    public const string LogoContentId = "smartfarm-logo";

    private const string SetupTitle = "Chào mừng đến với Smart Farm!";
    private const string SetupIntro = "Tài khoản của bạn đã sẵn sàng sử dụng.";
    private const string SetupAction = "Thiết lập mật khẩu";
    private const string SetupExpiry = "Đường dẫn có hiệu lực trong 24 giờ.";
    private const string RecoveryTitle = "Khôi phục mật khẩu";
    private const string RecoveryIntro = "Sử dụng mã bên dưới để thiết lập mật khẩu mới cho tài khoản của bạn.";
    private const string RecoveryLabel = "MÃ KHÔI PHỤC";
    private const string RecoveryExpiry = "Mã có hiệu lực trong 15 phút.";
    private const string DoNotShareCode = "Không chia sẻ mã này với bất kỳ ai.";
    private const string IgnoreUnexpectedEmail = "Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này.";
    private const string AutomatedEmail = "Đây là email được gửi tự động.";

    public static EmailMessage Setup(int id, string email, string name, string role, Uri link, int year)
    {
        var roleLabel = role switch
        {
            RoleNames.FarmEngineer => "Kỹ sư nông nghiệp (AE)",
            RoleNames.Technician => "Kỹ thuật viên (KTV)",
            RoleNames.FarmOwner => "Chủ nông trại",
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        const string help = "Cần hỗ trợ? Sử dụng chức năng Quên mật khẩu trên Smart Farm.";
        var body = Plain(SetupTitle, name, $"""
            {SetupIntro}

            Email đăng nhập: {email}
            Vai trò: {roleLabel}

            {SetupAction}: {link.AbsoluteUri}
            {SetupExpiry}

            {help}
            """, year);
        var html = Layout(SetupTitle, name, SetupIntro, $"""
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"
                   style="table-layout:fixed;margin:0 0 24px;">
            <tr><td bgcolor="#EDF5F0" style="padding:5px 14px;border-radius:10px;">
            <table width="100%" cellspacing="0" cellpadding="0" border="0" style="table-layout:fixed;font:15px/22px Arial,sans-serif;">
            <tr>
            <th scope="row" width="38%" align="left" valign="top" style="padding:12px 8px 12px 0;border-bottom:1px solid #D7E5DD;font-weight:normal;">Email đăng nhập</th>
            <td style="padding:12px 0;border-bottom:1px solid #D7E5DD;color:#07503F;font-weight:bold;word-break:break-all;word-wrap:break-word;">{H(email)}</td>
            </tr>
            <tr>
            <th scope="row" align="left" valign="top" style="padding:12px 8px 12px 0;font-weight:normal;">Vai trò</th>
            <td style="padding:12px 0;color:#07503F;font-weight:bold;">{H(roleLabel)}</td>
            </tr></table></td></tr></table>
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0">
            <tr><td align="center" bgcolor="#07503F" style="border-radius:8px;">
            <a href="{H(link.AbsoluteUri)}" style="display:block;padding:14px 16px;font:bold 17px/23px Arial,sans-serif;color:#FFFFFF;text-decoration:none;border-radius:8px;">{SetupAction} <span aria-hidden="true" style="padding-left:6px;">→</span></a>
            </td></tr></table>
            <p style="margin:12px 0 0;text-align:center;font-size:14px;">{SetupExpiry}</p>
            {Note("Cần hỗ trợ? Sử dụng chức năng <strong style=\"color:#07503F;\">Quên mật khẩu</strong> trên Smart Farm.")}
            """, year);
        return new(id, email, SetupSubject, body, "account-setup", html);
    }

    public static EmailMessage Recovery(int id, string email, string name, string code, int year)
    {
        var body = Plain(RecoveryTitle, name, $"""
            {RecoveryIntro}

            {RecoveryLabel}
            {code}
            {RecoveryExpiry}

            Lưu ý bảo mật:
            - {DoNotShareCode}
            - {IgnoreUnexpectedEmail}

            {AutomatedEmail}
            """, year);
        var html = Layout(RecoveryTitle, name, RecoveryIntro, $"""
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"
                   style="table-layout:fixed;margin:0 0 22px;">
            <tr><td align="center" bgcolor="#EDF5F0" style="padding:16px 14px;border-radius:10px;">
            <p style="margin:0;font:bold 14px/21px Arial,sans-serif;">{RecoveryLabel}</p>
            <p class="recovery-code" style="margin:8px 0 6px;font:bold 36px/1.25 Consolas,'Courier New',monospace;color:#07503F;letter-spacing:4px;text-align:center;">{H(code)}</p>
            <p style="margin:0;font:14px/21px Arial,sans-serif;">{RecoveryExpiry}</p>
            </td></tr></table>
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0">
            <tr><td style="padding:0 0 0 13px;border-left:3px solid #176849;font:15px/22px Arial,sans-serif;">
            <strong style="color:#07503F;">Lưu ý bảo mật</strong>
            <ul style="margin:5px 0 0;padding:0 0 0 19px;">
            <li style="margin:0 0 3px;">{DoNotShareCode}</li>
            <li>{IgnoreUnexpectedEmail}</li>
            </ul>
            </td></tr></table>
            {Note(AutomatedEmail)}
            """, year);
        return new(id, email, RecoverySubject, body, "password-reset", html);
    }

    private static string Plain(string title, string name, string body, int year) =>
        $"Smart Farm\n\n{title}\n\nXin chào {name},\n{body}\n\n{Footer(year)}";

    private static string Layout(string title, string name, string intro, string body, int year) => $$"""
        <!doctype html>
        <html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{{H(title)}}</title></head>
        <body style="margin:0;padding:0;background:#F5F6F7;color:#26312D;font-family:Arial,sans-serif;">
        <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" bgcolor="#F5F6F7">
        <tr><td align="center" style="padding:24px 12px;">
        <!--[if mso]><table role="presentation" width="580" cellspacing="0" cellpadding="0" border="0"><tr><td><![endif]-->
        <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" bgcolor="#FFFFFF"
               style="max-width:580px;border:1px solid #E2E8E4;border-radius:12px;">
        <tr><td bgcolor="#DDEFE4" style="padding:10px 22px;border-radius:11px 11px 0 0;">
        <table role="presentation" cellspacing="0" cellpadding="0" border="0"><tr>
        <td align="center" valign="middle" width="30" height="28" bgcolor="#07503F" style="border-radius:5px;">
        <img src="cid:{{LogoContentId}}" width="18" height="17" alt="" style="display:block;border:0;"></td>
        <td style="padding-left:9px;color:#07503F;font:bold 16px/22px Arial,sans-serif;">Smart Farm</td>
        </tr></table></td></tr>
        <tr><td style="padding:26px 22px 24px;font:16px/24px Arial,sans-serif;color:#26312D;">
        <h1 style="margin:0 0 16px;color:#07503F;font:bold 29px/1.18 Arial,sans-serif;">{{H(title)}}</h1>
        <p style="margin:0 0 22px;">Xin chào {{H(name)}},<br>{{H(intro)}}</p>
        {{body}}
        </td></tr><tr><td align="center" bgcolor="#EDF5F0" style="padding:14px 12px;border-radius:0 0 11px 11px;color:#26312D;font:14px/20px Arial,sans-serif;">{{Footer(year)}}</td></tr>
        </table><!--[if mso]></td></tr></table><![endif]--></td></tr></table></body></html>
        """;

    private static string Note(string content) =>
        $"<p style=\"margin:22px 0 0;padding:15px 0 0;border-top:1px solid #DCE5E0;text-align:center;font-size:14px;\">{content}</p>";

    private static string Footer(int year) => $"© {year.ToString(CultureInfo.InvariantCulture)} Smart Farm";
    private static string H(string text) => WebUtility.HtmlEncode(text);
}

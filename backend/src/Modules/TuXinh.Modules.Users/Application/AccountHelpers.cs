using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Users.Application;

/// <summary>IP và trình duyệt của request hiện tại — cho bằng chứng đồng ý, nhật ký, danh sách phiên.</summary>
internal sealed class RequestInfo(IHttpContextAccessor accessor)
{
    public string? Ip => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;
}

internal static partial class Validation
{
    public const int PasswordMin = 8;
    public const int PasswordMax = 128;

    /// <summary>Tối thiểu 8 ký tự, có cả chữ và số. Không ép ký tự đặc biệt (khó nhớ, người dùng ghi ra giấy).</summary>
    public static string? CheckPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < PasswordMin)
        {
            return $"Mật khẩu tối thiểu {PasswordMin} ký tự.";
        }

        if (password.Length > PasswordMax)
        {
            return $"Mật khẩu tối đa {PasswordMax} ký tự.";
        }

        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            return "Mật khẩu cần có cả chữ và số.";
        }

        return null;
    }

    public static bool IsEmail(string? email) =>
        email is { Length: >= 5 and <= 254 } && EmailRegex().IsMatch(email.Trim());

    public static string? CheckDisplayName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length < 2 || trimmed.Length > 60)
        {
            return "Tên hiển thị từ 2 đến 60 ký tự.";
        }

        return trimmed.Any(char.IsControl) ? "Tên hiển thị có ký tự không hợp lệ." : null;
    }

    /// <summary>"0901 234 567", "+84901234567" → "0901234567". Null nếu không phải số di động Việt Nam.</summary>
    public static string? NormalizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return null;
        }

        var digits = new string(phone.Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (digits.StartsWith("+84", StringComparison.Ordinal))
        {
            digits = "0" + digits[3..];
        }
        else if (digits.StartsWith("84", StringComparison.Ordinal) && digits.Length == 11)
        {
            digits = "0" + digits[2..];
        }

        return MobileRegex().IsMatch(digits) ? digits : null;
    }

    public static bool IsZaloUrl(string url) => ZaloRegex().IsMatch(url);

    public static bool IsUsername(string username) =>
        username.Length is >= 3 and <= 30 && UsernameRegex().IsMatch(username) && !ReservedUsernames.Contains(username);

    /// <summary>Không cho đặt tên trùng đường dẫn hệ thống hoặc dễ giả mạo.</summary>
    public static readonly HashSet<string> ReservedUsernames =
    [
        "admin", "administrator", "api", "app", "auth", "support", "ho-tro", "help", "shop", "tin", "tim-kiem",
        "dang-nhap", "dang-ky", "dang-tin", "tai-khoan", "root", "system", "mod", "moderator", "kiem-duyet",
        "tuxinh", "tu-xinh", "official", "chinh-thuc", "null", "undefined", "me", "settings",
    ];

    [GeneratedRegex("""^[^\s@<>()\[\],;:"]+@[^\s@<>()\[\],;:"]+\.[^\s@<>()\[\],;:"]{2,}$""")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^0(3|5|7|8|9)\d{8}$")]
    private static partial Regex MobileRegex();

    [GeneratedRegex(@"^https://zalo\.me/[\w.-]{3,60}$")]
    private static partial Regex ZaloRegex();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex UsernameRegex();
}

internal sealed class UsernameGenerator(AppDbContext db)
{
    /// <summary>"Thảo Vy Closet" → "thao-vy-closet"; trùng thì thêm số ngẫu nhiên: "thao-vy-closet-4821".</summary>
    public async Task<string> GenerateAsync(string displayName, CancellationToken ct)
    {
        var baseName = VietnameseText.Slugify(displayName, 24).Trim('-');
        if (baseName.Length < 3 || Validation.ReservedUsernames.Contains(baseName))
        {
            baseName = $"tu-xinh-{baseName}".Trim('-');
        }

        if (Validation.IsUsername(baseName) && !await db.Set<User>().AnyAsync(u => u.Username == baseName, ct))
        {
            return baseName;
        }

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var candidate = $"{baseName}-{Random.Shared.Next(1000, 99999)}";
            if (!await db.Set<User>().AnyAsync(u => u.Username == candidate, ct))
            {
                return candidate;
            }
        }

        return $"{baseName}-{Guid.NewGuid().ToString("N")[..8]}";
    }
}

/// <summary>Đồng ý Điều khoản / Quy chế / xử lý dữ liệu cá nhân theo phiên bản hiện hành (mục 6.7).</summary>
internal sealed class ConsentService(AppDbContext db, IAppSettings settings, RequestInfo request, TimeProvider clock)
{
    /// <summary>
    /// Văn bản đang yêu cầu đồng ý + phiên bản. Quy chế hoạt động chỉ áp dụng khi mở sàn (listing.posting_mode = "everyone");
    /// chế độ shop tự bán không có Quy chế → không bắt đồng ý, bật sàn lại thì người dùng phải đồng ý Quy chế.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> CurrentVersionsAsync(CancellationToken ct)
    {
        var versions = new Dictionary<string, string>
        {
            [LegalDocuments.Terms] = await settings.GetAsync(SettingKeys.LegalTermsVersion, "1", ct),
            [LegalDocuments.Privacy] = await settings.GetAsync(SettingKeys.LegalPrivacyVersion, "1", ct),
        };
        if (await settings.GetAsync(SettingKeys.PostingMode, PostingModes.Staff, ct) == PostingModes.Everyone)
        {
            versions[LegalDocuments.Rules] = await settings.GetAsync(SettingKeys.LegalRulesVersion, "1", ct);
        }

        return versions;
    }

    /// <summary>Văn bản người dùng chưa đồng ý ở phiên bản hiện hành (văn bản đổi phiên bản → phải đồng ý lại).</summary>
    public async Task<IReadOnlyList<PendingConsentDto>> PendingAsync(Guid userId, CancellationToken ct)
    {
        var current = await CurrentVersionsAsync(ct);
        var accepted = await db.Set<UserConsent>().AsNoTracking()
            .Where(c => c.UserId == userId && c.WithdrawnAt == null)
            .Select(c => new { c.Document, c.Version })
            .ToListAsync(ct);
        return current
            .Where(d => !accepted.Any(a => a.Document == d.Key && a.Version == d.Value))
            .Select(d => new PendingConsentDto(d.Key, d.Value))
            .ToList();
    }

    /// <summary>Thêm bằng chứng đồng ý cho các văn bản (phiên bản hiện hành). Gọi trước SaveChanges.</summary>
    public async Task AddAsync(Guid userId, IEnumerable<string> documents, AuditLog audit, CancellationToken ct)
    {
        var current = await CurrentVersionsAsync(ct);
        var now = clock.GetUtcNow();
        foreach (var document in documents.Distinct())
        {
            if (current.TryGetValue(document, out var version))
            {
                db.Add(new UserConsent(userId, document, version, now, request.Ip, request.UserAgent));
                audit.Add(userId, AuditActions.ConsentAccepted, document, null, version);
            }
        }
    }
}

/// <summary>Ghi nhật ký tài khoản (mục 6.8). Thêm vào DbContext, lưu cùng SaveChanges của thao tác.</summary>
internal sealed class AuditLog(AppDbContext db, RequestInfo request, TimeProvider clock)
{
    public void Add(Guid userId, string action, string? field = null, string? oldValue = null, string? newValue = null) =>
        db.Add(new UserAuditEntry(userId, action, clock.GetUtcNow(), request.Ip, request.UserAgent, field, oldValue, newValue));

    /// <summary>So sánh từng trường, mỗi trường đổi giá trị là một dòng nhật ký (trường, cũ, mới).</summary>
    public void Changes(Guid userId, string action, params (string Field, string? Old, string? New)[] changes)
    {
        foreach (var (field, oldValue, newValue) in changes.Where(c => c.Old != c.New))
        {
            Add(userId, action, field, oldValue, newValue);
        }
    }
}

/// <summary>Email giao dịch (xác thực, đặt lại mật khẩu). Nội dung người dùng nhập đều được HTML-encode.</summary>
/// <summary>Một dòng trong email gộp: tiêu đề, nội dung chữ thuần, link tuyệt đối (null = không có link).</summary>
internal sealed record DigestLine(string Title, string Body, string? Url);

internal static class EmailTemplates
{
    public static (string Subject, string Html, string Text) VerifyEmail(string displayName, string link) => Build(
        "Xác thực email tài khoản Tủ Xinh",
        displayName,
        "Bấm nút dưới đây để xác thực email. Link có hiệu lực trong 24 giờ.",
        "Xác thực email",
        link,
        "Nếu bạn không đăng ký tài khoản Tủ Xinh, hãy bỏ qua email này.");

    public static (string Subject, string Html, string Text) ResetPassword(string displayName, string link) => Build(
        "Đặt lại mật khẩu Tủ Xinh",
        displayName,
        "Bạn (hoặc ai đó) vừa yêu cầu đặt lại mật khẩu. Link có hiệu lực trong 1 giờ và chỉ dùng được một lần.",
        "Đặt mật khẩu mới",
        link,
        "Nếu không phải bạn yêu cầu, hãy bỏ qua email này — mật khẩu hiện tại vẫn giữ nguyên.");

    /// <summary>Email gửi ngay (khoá / mở khoá tài khoản). Nội dung chữ thuần, xuống dòng giữ nguyên.</summary>
    public static (string Subject, string Html, string Text) Notice(string displayName, string subject, string message, string? link, string manageUrl)
    {
        var html = WebUtility.HtmlEncode(message).Replace("\n", "<br>", StringComparison.Ordinal);
        var m =WebUtility.HtmlEncode(manageUrl);
        return Build(subject, displayName, html, "Mở Tủ Xinh", link,
            $"""Đây là email bắt buộc về tài khoản của bạn. <a href="{m}" style="color:#6b5a63">Tắt các email thông báo khác</a>.""",
            message,
            $"Đây là email bắt buộc về tài khoản của bạn. Tắt các email thông báo khác: {manageUrl}");
    }

    /// <summary>Email gộp cuối ngày (mục 6.5): danh sách thông báo chưa đọc + link hủy từng loại và hủy tất cả.</summary>
    public static (string Subject, string Html, string Text) Digest(
        string displayName, IReadOnlyList<DigestLine> lines, int moreCount, string allUrl,
        IReadOnlyList<(string Label, string Url)> unsubscribeByCategory, string unsubscribeAllUrl)
    {
        var total = lines.Count + moreCount;
        var subject = total == 1 ? lines[0].Title : $"Bạn có {total} thông báo mới trên Tủ Xinh";
        var items = string.Concat(lines.Select(l =>
        {
            var title = WebUtility.HtmlEncode(l.Title);
            var titleHtml = l.Url is null ? title
                : $"""<a href="{WebUtility.HtmlEncode(l.Url)}" style="color:#d63369;text-decoration:none">{title}</a>""";
            return $"""<li style="margin:0 0 14px"><strong>{titleHtml}</strong><br><span style="color:#4a3a42">{WebUtility.HtmlEncode(l.Body).Replace("\n", "<br>", StringComparison.Ordinal)}</span></li>""";
        }));
        var more = moreCount > 0 ? $"<p>… và {moreCount} thông báo khác.</p>" : string.Empty;
        var intro = $"""Đây là các thông báo mới của bạn trong ngày:</p><ul style="padding-left:18px;margin:16px 0">{items}</ul>{more}<p style="margin:0">""";

        var footerHtml = string.Join("<br>", unsubscribeByCategory
            .Select(c => $"""Không muốn nhận email về {WebUtility.HtmlEncode(c.Label)}? <a href="{WebUtility.HtmlEncode(c.Url)}" style="color:#6b5a63">Hủy đăng ký</a>""")
            .Append($"""<a href="{WebUtility.HtmlEncode(unsubscribeAllUrl)}" style="color:#6b5a63">Hủy nhận tất cả email thông báo</a>"""));
        var textItems = string.Join("\n\n", lines.Select(l => $"- {l.Title}\n  {l.Body}{(l.Url is null ? "" : $"\n  {l.Url}")}"));
        var textFooter = string.Join("\n", unsubscribeByCategory.Select(c => $"Hủy nhận email về {c.Label}: {c.Url}")
            .Append($"Hủy nhận tất cả email thông báo: {unsubscribeAllUrl}"));
        return Build(subject, displayName, intro, "Xem tất cả thông báo", allUrl, footerHtml,
            $"Đây là các thông báo mới của bạn trong ngày:\n\n{textItems}{(moreCount > 0 ? $"\n\n… và {moreCount} thông báo khác." : "")}",
            textFooter);
    }

    /// <param name="footer">HTML đã encode (có thể chứa link hủy đăng ký).</param>
    /// <param name="textFooter">Bản chữ thuần của footer; null = dùng nguyên <paramref name="footer"/> (khi footer không có thẻ HTML).</param>
    private static (string, string, string) Build(string subject, string name, string intro, string button, string? link, string footer,
        string? textIntro = null, string? textFooter = null)
    {
        var n = WebUtility.HtmlEncode(name);
        var l = WebUtility.HtmlEncode(link ?? string.Empty);
        var buttonHtml = link is null ? string.Empty
            : $"""
                <p style="margin:24px 0"><a href="{l}" style="background:#d63369;color:#fff;padding:12px 22px;border-radius:999px;text-decoration:none;font-weight:700">{button}</a></p>
                <p style="font-size:13px;color:#6b5a63">Nếu nút không bấm được, mở link sau:<br><a href="{l}" style="color:#d63369;word-break:break-all">{l}</a></p>
                """;
        var html = $"""
            <!doctype html><html lang="vi"><body style="margin:0;padding:24px;background:#faf6f8;font-family:Arial,sans-serif;color:#2a1a22">
            <div style="max-width:520px;margin:0 auto;background:#fff;border-radius:16px;padding:28px">
            <p style="font-size:22px;font-weight:700;color:#d63369;margin:0 0 16px">Tủ Xinh</p>
            <p>Chào {n},</p>
            <p>{intro}</p>
            {buttonHtml}
            <p style="font-size:13px;color:#6b5a63">{footer}</p>
            </div></body></html>
            """;
        var linkText = link is null ? string.Empty : $"{button}: {link}\n\n";
        var text = $"Chào {name},\n\n{textIntro ?? intro}\n\n{linkText}{textFooter ?? footer}\n\nTủ Xinh";
        return (subject, html, text);
    }
}

using System.Security.Cryptography;
using Hangfire;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using TuXinh.Modules.Users.Application;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Email;

namespace TuXinh.Modules.Users.Infrastructure;

/// <summary>
/// Ghi thông báo lên chuông (mục 6.5). Email: loại "tài khoản" gửi ngay; loại khác chờ job gộp cuối ngày
/// (<see cref="NotificationDigestJob"/>), lúc đó mới xét cài đặt email của người dùng — đổi cài đặt trong ngày vẫn có hiệu lực.
/// Ghi bằng một câu INSERT riêng, không qua change tracker: nơi gọi đã SaveChanges xong, notifier không được lưu hộ thứ gì khác.
/// </summary>
internal sealed class AccountNotifier(
    AppDbContext db,
    IEmailQueue email,
    UnsubscribeLinks unsubscribe,
    IOptions<AuthOptions> options,
    TimeProvider clock,
    ILogger<AccountNotifier> logger) : IAccountNotifier
{
    public Task NotifyAsync(Guid userId, string category, string subject, string message, string? linkPath, CancellationToken ct) =>
        NotifyManyAsync([userId], category, subject, message, linkPath, ct);

    public async Task NotifyManyAsync(IReadOnlyCollection<Guid> userIds, string category, string subject, string message, string? linkPath, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        if (linkPath is not null && (!linkPath.StartsWith('/') || linkPath.StartsWith("//", StringComparison.Ordinal)))
        {
            throw new ArgumentException("linkPath phải là đường dẫn nội bộ.", nameof(linkPath));
        }

        var immediate = category == NoticeCategories.Account;
        var status = immediate ? NotificationEmailStatus.Sent : NotificationEmailStatus.Pending;
        var now = clock.GetUtcNow();
        var inserted = await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO users.notifications (user_id, category, title, body, link_path, created_at, email_status, emailed_at)
            SELECT u.id, @category, @title, @body, @link, @now, @status, @emailed
            FROM users.users AS u
            WHERE u.id = ANY(@ids)
            """,
            [
                new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = ids },
                new NpgsqlParameter("category", category),
                new NpgsqlParameter("title", Truncate(subject, 200)),
                new NpgsqlParameter("body", Truncate(message, 1000)),
                new NpgsqlParameter("link", NpgsqlDbType.Text) { Value = (object?)linkPath ?? DBNull.Value },
                new NpgsqlParameter("now", now),
                new NpgsqlParameter("status", status.ToString()),
                new NpgsqlParameter("emailed", NpgsqlDbType.TimestampTz) { Value = immediate ? now : DBNull.Value },
            ],
            ct);
        logger.LogInformation("Notice {Category} stored for {Count} users", category, inserted);

        if (!immediate)
        {
            return;
        }

        // Khoá / mở khoá tài khoản: email ngay, không chờ gộp, không tắt được.
        var users = await db.Set<User>().AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.Email != null && u.EmailVerifiedAt != null)
            .Select(u => new { u.Id, u.Email, u.DisplayName })
            .ToListAsync(ct);
        foreach (var user in users)
        {
            var link = linkPath is null ? null : options.Value.WebBaseUrl.TrimEnd('/') + linkPath;
            var (s, html, text) = EmailTemplates.Notice(user.DisplayName, subject, message, link, unsubscribe.ManageUrl(user.Id));
            email.Enqueue(new EmailMessage(user.Email!, s, html, text));
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}

/// <summary>
/// Link hủy nhận email trong mọi email thông báo (mục 6.5). Mã ký bằng DataProtection (không đoán/sửa được), không hết hạn
/// — email cũ vẫn hủy được. Trang web hỏi xác nhận trước khi hủy (máy quét link của hộp thư không tự bấm hủy hộ),
/// riêng nút "Hủy đăng ký" của Gmail/Yahoo gọi thẳng API theo chuẩn one-click (RFC 8058).
/// </summary>
internal sealed class UnsubscribeLinks(IDataProtectionProvider protection, IOptions<AuthOptions> options)
{
    public const string All = "all";

    private IDataProtector Protector => protection.CreateProtector("TuXinh.Users.Unsubscribe.v1");

    public string Token(Guid userId, string category) => Protector.Protect($"{userId:N}|{category}");

    public (Guid UserId, string Category)? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 500)
        {
            return null;
        }

        try
        {
            var parts = Protector.Unprotect(token).Split('|');
            return parts.Length == 2 && Guid.TryParseExact(parts[0], "N", out var id) && (parts[1] == All || NoticeCategories.Optional.Contains(parts[1]))
                ? (id, parts[1])
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Trang web xác nhận hủy một loại (hoặc tất cả) email thông báo.</summary>
    public string PageUrl(Guid userId, string category) =>
        $"{options.Value.WebBaseUrl.TrimEnd('/')}/huy-dang-ky?t={Uri.EscapeDataString(Token(userId, category))}";

    /// <summary>Link "Quản lý thông báo" trong email: tắt toàn bộ email không bắt buộc.</summary>
    public string ManageUrl(Guid userId) => PageUrl(userId, All);

    /// <summary>Header List-Unsubscribe (one-click). Null khi chưa cấu hình địa chỉ công khai của API.</summary>
    public IReadOnlyDictionary<string, string>? OneClickHeaders(Guid userId)
    {
        if (string.IsNullOrWhiteSpace(options.Value.ApiBaseUrl))
        {
            return null;
        }

        var url = $"{options.Value.ApiBaseUrl.TrimEnd('/')}/api/v1/notifications/unsubscribe/one-click?t={Uri.EscapeDataString(Token(userId, All))}";
        return new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = $"<{url}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        };
    }
}

/// <summary>
/// Email gộp theo ngày (mục 6.5): mỗi người tối đa 1 email/ngày, liệt kê thông báo chưa đọc mà người đó còn bật email.
/// Thông báo đã đọc trên web trước giờ gộp thì không gửi lại qua email. Dọn thông báo quá 90 ngày.
/// </summary>
internal sealed class NotificationDigestJob(
    AppDbContext db,
    IEmailQueue email,
    UnsubscribeLinks unsubscribe,
    IOptions<AuthOptions> options,
    TimeProvider clock,
    ILogger<NotificationDigestJob> logger)
{
    private const int UsersPerBatch = 200;
    private const int MaxItemsInEmail = 20;

    [DisableConcurrentExecution(timeoutInSeconds: 1800)]
    [AutomaticRetry(Attempts = 1)]
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Set<Notification>().Where(n => n.CreatedAt < now.AddDays(-90)).ExecuteDeleteAsync(ct);

        var sentEmails = 0;
        while (true)
        {
            var userIds = await db.Set<Notification>()
                .Where(n => n.EmailStatus == NotificationEmailStatus.Pending)
                .Select(n => n.UserId)
                .Distinct()
                .OrderBy(id => id)
                .Take(UsersPerBatch)
                .ToListAsync(ct);
            if (userIds.Count == 0)
            {
                break;
            }

            var users = await db.Set<User>().AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id, u.Email, u.DisplayName, u.Status,
                    Verified = u.EmailVerifiedAt != null,
                    u.EmailOnListingStatus, u.EmailOnFollowedSeller, u.EmailOnFavoriteChange, u.EmailOnSavedSearch,
                })
                .ToDictionaryAsync(u => u.Id, ct);
            var pending = await db.Set<Notification>()
                .Where(n => userIds.Contains(n.UserId) && n.EmailStatus == NotificationEmailStatus.Pending)
                .OrderBy(n => n.Id)
                .ToListAsync(ct);

            foreach (var group in pending.GroupBy(n => n.UserId))
            {
                var items = group.ToList();
                items.ForEach(n => n.EmailStatus = NotificationEmailStatus.Skipped);
                if (!users.TryGetValue(group.Key, out var u) || u.Email is null || !u.Verified || u.Status != UserStatus.Active)
                {
                    continue;
                }

                bool Wants(string category) => category switch
                {
                    NoticeCategories.ListingStatus => u.EmailOnListingStatus,
                    NoticeCategories.FollowedSeller => u.EmailOnFollowedSeller,
                    NoticeCategories.FavoriteChange => u.EmailOnFavoriteChange,
                    NoticeCategories.SavedSearch => u.EmailOnSavedSearch,
                    _ => true,
                };

                var send = items.Where(n => n.ReadAt is null && Wants(n.Category)).OrderByDescending(n => n.Id).ToList();
                if (send.Count == 0)
                {
                    continue;
                }

                var web = options.Value.WebBaseUrl.TrimEnd('/');
                var lines = send.Take(MaxItemsInEmail)
                    .Select(n => new DigestLine(n.Title, n.Body, n.LinkPath is null ? null : web + n.LinkPath))
                    .ToList();
                var categoryLinks = send.Select(n => n.Category).Distinct()
                    .Where(c => NoticeCategories.Optional.Contains(c))
                    .Select(c => (NoticeLabels.Of(c), unsubscribe.PageUrl(u.Id, c)))
                    .ToList();
                var (subject, html, text) = EmailTemplates.Digest(
                    u.DisplayName, lines, send.Count - lines.Count, web + "/thong-bao", categoryLinks, unsubscribe.ManageUrl(u.Id));
                email.Enqueue(new EmailMessage(u.Email, subject, html, text, unsubscribe.OneClickHeaders(u.Id)));
                foreach (var n in send)
                {
                    n.EmailStatus = NotificationEmailStatus.Sent;
                    n.EmailedAt = now;
                }

                sentEmails++;
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        logger.LogInformation("Notification digest: {Count} emails queued", sentEmails);
    }
}

/// <summary>Tên loại thông báo hiển thị cho người dùng (email, trang hủy đăng ký).</summary>
internal static class NoticeLabels
{
    public static string Of(string category) => category switch
    {
        NoticeCategories.ListingStatus => "trạng thái tin của bạn (duyệt, từ chối, sắp hết hạn)",
        NoticeCategories.FollowedSeller => "tin mới của người bán bạn theo dõi",
        NoticeCategories.FavoriteChange => "tin đã lưu giảm giá hoặc đã bán",
        NoticeCategories.SavedSearch => "tin mới khớp tìm kiếm đã lưu",
        UnsubscribeLinks.All => "tất cả email thông báo",
        _ => category,
    };
}

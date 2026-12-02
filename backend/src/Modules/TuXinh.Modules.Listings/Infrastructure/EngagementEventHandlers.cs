using System.Globalization;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.Persistence.Outbox;

namespace TuXinh.Modules.Listings.Infrastructure;

/// <summary>
/// Thông báo theo sự kiện của tin (mục 6.5): người bán đang theo dõi đăng tin mới, tin đã lưu giảm giá / đã bán.
/// Chạy từ outbox (sau khi giao dịch đã commit), nên đọc lại trạng thái hiện tại của tin trước khi báo.
/// </summary>
internal sealed class EngagementEventHandlers(
    AppDbContext db,
    IAccountNotifier notifier,
    IUserRelations relations,
    ISellerDirectory sellers,
    ILogger<EngagementEventHandlers> logger)
    : IDomainEventHandler<ListingPublished>, IDomainEventHandler<ListingSold>, IDomainEventHandler<ListingPriceDropped>
{
    public async Task HandleAsync(ListingPublished e, CancellationToken ct)
    {
        // Chỉ lần hiển thị đầu tiên: duyệt lại sau khi sửa, hiện lại sau khi ẩn không phải "tin mới".
        if (!e.FirstTime || await LoadAsync(e.ListingId, ListingStatus.Active, ct) is not { } l)
        {
            return;
        }

        var followers = await relations.GetFollowerIdsAsync(e.SellerId, ct);
        if (followers.Count == 0)
        {
            return;
        }

        var seller = (await sellers.GetManyAsync([e.SellerId], ct)).GetValueOrDefault(e.SellerId);
        if (seller is null)
        {
            return;
        }

        await notifier.NotifyManyAsync(followers, NoticeCategories.FollowedSeller,
            $"{seller.DisplayName} vừa đăng tin mới",
            $"{l.Title} — {Price(l.Price)}",
            Path(l), ct);
        logger.LogInformation("Listing {Seq} published: notified {Count} followers", l.Seq, followers.Count);
    }

    public async Task HandleAsync(ListingSold e, CancellationToken ct)
    {
        if (await LoadAsync(e.ListingId, ListingStatus.Sold, ct) is not { } l)
        {
            return;
        }

        var fans = await FansAsync(e.ListingId, e.SellerId, ct);
        await notifier.NotifyManyAsync(fans, NoticeCategories.FavoriteChange,
            "Tin bạn đã lưu đã bán",
            $"{l.Title} đã được người bán đánh dấu đã bán. Xem các món tương tự ngay trên trang tin.",
            Path(l), ct);
    }

    public async Task HandleAsync(ListingPriceDropped e, CancellationToken ct)
    {
        // Sửa giá xong mà tin quay về chờ duyệt, hoặc sau đó lại tăng giá → không báo.
        if (await LoadAsync(e.ListingId, ListingStatus.Active, ct) is not { } l || l.Price >= e.OldPrice)
        {
            return;
        }

        var fans = await FansAsync(e.ListingId, e.SellerId, ct);
        await notifier.NotifyManyAsync(fans, NoticeCategories.FavoriteChange,
            "Tin bạn đã lưu vừa giảm giá",
            $"{l.Title}: từ {Price(e.OldPrice)} còn {Price(l.Price)}.",
            Path(l), ct);
    }

    /// <summary>Người đã lưu tin, trừ người bán và người đã chặn người bán.</summary>
    private async Task<IReadOnlyList<Guid>> FansAsync(Guid listingId, Guid sellerId, CancellationToken ct)
    {
        var ids = await db.Set<ListingFavorite>().AsNoTracking()
            .Where(f => f.ListingId == listingId && f.UserId != sellerId)
            .Select(f => f.UserId)
            .ToListAsync(ct);
        return await relations.ExcludeBlockersAsync(ids, sellerId, ct);
    }

    private Task<ListingRef?> LoadAsync(Guid id, ListingStatus status, CancellationToken ct) =>
        db.Set<Listing>().AsNoTracking()
            .Where(l => l.Id == id && l.Status == status)
            .Select(l => new ListingRef(l.Seq, l.Slug, l.Title, l.Price))
            .FirstOrDefaultAsync(ct);

    private static string Path(ListingRef l) => $"/tin/{l.Slug}-{l.Seq}";

    internal static string Price(decimal vnd) =>
        vnd == 0 ? "Miễn phí" : vnd.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";

    private sealed record ListingRef(long Seq, string Slug, string Title, decimal Price);
}

/// <summary>Nhắc người bán trước 3 ngày khi tin sắp hết hạn (mục 4.4, 6.5). Mỗi kỳ hiển thị nhắc 1 lần.</summary>
internal sealed class ExpiryReminderJob(AppDbContext db, IAccountNotifier notifier, TimeProvider clock, ILogger<ExpiryReminderJob> logger)
{
    private const int DaysBefore = 3;
    private const int Batch = 500;

    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.Set<Listing>()
            .Where(l => l.Status == ListingStatus.Active && l.ExpiryRemindedAt == null && l.ExpiresAt != null && l.ExpiresAt <= now.AddDays(DaysBefore))
            .OrderBy(l => l.ExpiresAt)
            .Take(Batch)
            .ToListAsync(ct);
        if (due.Count == 0)
        {
            return;
        }

        due.ForEach(l => l.MarkExpiryReminded(now));
        await db.SaveChangesAsync(ct);

        var vn = TimeSpan.FromHours(7);
        foreach (var l in due)
        {
            var date = l.ExpiresAt!.Value.ToOffset(vn).ToString("HH:mm 'ngày' dd/MM", CultureInfo.InvariantCulture);
            await notifier.NotifyAsync(l.SellerId, NoticeCategories.ListingStatus,
                $"Tin “{l.Title}” sắp hết hạn",
                $"Tin sẽ tự ẩn lúc {date}. Nếu vẫn còn hàng, sau khi hết hạn bấm “Còn hàng” trong Tin của tôi để hiển thị lại; đã bán thì bấm “Đã bán”.",
                "/tin-cua-toi", ct);
        }

        logger.LogInformation("Expiry reminders sent for {Count} listings", due.Count);
    }
}

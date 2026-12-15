using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;

namespace TuXinh.Modules.Listings.Application;

internal sealed class ListingQueries(
    AppDbContext db,
    IListingSearch search,
    ListingCardFactory cards,
    ICatalogReader catalog,
    ISellerDirectory sellers,
    IAppSettings settings,
    IMemoryCache memory,
    TimeProvider clock)
{
    private const int HomeBlockSize = 10;

    // Trang công khai chỉ hiện các trạng thái này. "Đã bán"/"Hết hạn" vẫn giữ trang để không mất SEO (mục 4.4).
    private static readonly ListingStatus[] PubliclyVisible = [ListingStatus.Active, ListingStatus.Sold, ListingStatus.Expired];

    public async Task<HomeFeed> GetHomeAsync(CancellationToken ct)
    {
        var hot = await GetHotAsync(ct);
        var recent = await search.SearchAsync(new ListingSearchQuery { Sort = ListingSorts.Newest, Limit = HomeBlockSize }, ct);
        var categories = await catalog.GetCategoryTreeAsync(ct);
        return new HomeFeed(hot, recent.Items, categories.Where(c => c.IsFeatured).ToList());
    }

    /// <summary>
    /// "HOT hôm nay" (mục 5.1): điểm = xem×w1 + yêu thích×w2 + liên hệ×w3 trong 24 giờ qua (hệ số admin chỉnh),
    /// mỗi người bán tối đa N tin; tin biên tập ghim tay đứng đầu.
    /// </summary>
    private async Task<IReadOnlyList<ListingCard>> GetHotAsync(CancellationToken ct)
    {
        var weights = await settings.GetAsync(SettingKeys.HotWeights, new HotWeightsSetting(1, 3, 5), ct);
        var maxPerSeller = await settings.GetAsync(SettingKeys.HotMaxPerSeller, 2, ct);
        var now = clock.GetUtcNow();

        var pinned = await db.Set<HomePin>().AsNoTracking()
            .Where(p => p.PinnedUntil > now)
            .Join(db.Set<Listing>().Where(l => l.Status == ListingStatus.Active), p => p.ListingId, l => l.Id, (p, l) => new { p.SortOrder, l.Seq })
            .OrderBy(x => x.SortOrder)
            .Select(x => x.Seq)
            .Take(HomeBlockSize)
            .ToListAsync(ct);

        var ranked = await db.Database.SqlQueryRaw<long>(
            """
            WITH score AS (
                SELECT a.listing_id,
                       SUM(a.views * @wv + a.favorites * @wf + a.contacts * @wc) AS score
                FROM listings.listing_activity_hourly a
                WHERE a.hour_start >= @since
                GROUP BY a.listing_id
            ), ranked AS (
                SELECT l.seq, s.score,
                       ROW_NUMBER() OVER (PARTITION BY l.seller_id ORDER BY s.score DESC, l.seq DESC) AS rn
                FROM score s
                JOIN listings.listings l ON l.id = s.listing_id
                WHERE l.status = 'Active'
            )
            SELECT seq AS "Value" FROM ranked
            WHERE rn <= @maxPerSeller
            ORDER BY score DESC, seq DESC
            LIMIT @limit
            """,
            new NpgsqlParameter("wv", weights.View),
            new NpgsqlParameter("wf", weights.Favorite),
            new NpgsqlParameter("wc", weights.Contact),
            new NpgsqlParameter("since", now.AddHours(-24)),
            new NpgsqlParameter("maxPerSeller", maxPerSeller),
            new NpgsqlParameter("limit", HomeBlockSize * 2))
            .ToListAsync(ct);

        var seqs = pinned.Concat(ranked.Where(s => !pinned.Contains(s))).Take(HomeBlockSize).ToList();
        return await cards.LoadBySeqsAsync(db.Set<Listing>(), seqs, ct);
    }

    public async Task<ListingDetail?> GetDetailAsync(long seq, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().AsNoTracking()
            .Include(l => l.Images)
            .FirstOrDefaultAsync(l => l.Seq == seq && PubliclyVisible.Contains(l.Status), ct);
        if (listing is null)
        {
            return null;
        }

        var category = await catalog.GetCategoryAsync(listing.CategoryId, ct);
        var provinces = await catalog.GetProvincesAsync(ct);
        var ward = listing.WardCode is null ? null : await catalog.GetWardAsync(listing.WardCode, ct);

        var seller = (await sellers.GetManyAsync([listing.SellerId], ct)).GetValueOrDefault(listing.SellerId);
        if (seller is null)
        {
            // Người bán đã bị khoá/xoá: không hiển thị tin.
            return null;
        }

        var sellerCounts = await db.Set<Listing>().AsNoTracking()
            .Where(l => l.SellerId == listing.SellerId && (l.Status == ListingStatus.Active || l.Status == ListingStatus.Sold))
            .GroupBy(l => l.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var similar = await search.SearchAsync(new ListingSearchQuery
        {
            CategoryIds = category is null ? null : [listing.CategoryId],
            ExcludeListingId = listing.Id,
            Limit = 10,
        }, ct);

        var now = clock.GetUtcNow();
        return new ListingDetail(
            listing.Seq,
            listing.Slug,
            listing.Title,
            listing.Description,
            listing.Price,
            listing.IsNegotiable,
            DeliveryCodes.ToCodes(listing.Delivery),
            DeliveryCodes.ToCode(listing.ShippingFee),
            listing.Status.ToString(),
            category?.Breadcrumb ?? [],
            ReadAttributes(listing.Attributes, category?.Attributes ?? []),
            provinces.FirstOrDefault(p => p.Code == listing.ProvinceCode)?.Name ?? listing.ProvinceCode,
            ward?.Name,
            listing.Images.OrderByDescending(i => i.IsCover).ThenBy(i => i.SortOrder)
                .Select(i => new ImageUrls(cards.ImageUrl(i.StorageKey, "sm"), cards.ImageUrl(i.StorageKey, "md"), cards.ImageUrl(i.StorageKey, "lg"), i.Width, i.Height))
                .ToList(),
            listing.YoutubeId,
            listing.PublishedAt,
            listing.BumpedAt,
            listing.FavoriteCount,
            new SellerBlock(
                seller.DisplayName, seller.Username, seller.AvatarUrl, seller.PhoneVerified, seller.IsFoundingSeller, seller.JoinedAt,
                sellerCounts.FirstOrDefault(c => c.Status == ListingStatus.Active)?.Count ?? 0,
                sellerCounts.FirstOrDefault(c => c.Status == ListingStatus.Sold)?.Count ?? 0),
            seller.IsNewAccount(now) || !seller.PhoneVerified ? "strong" : "normal",
            similar.Items);
    }

    /// <summary>Trang người bán /shop/{username} (mục 6.3): thông tin công khai + số tin. Danh sách tin lấy qua /listings?seller=.</summary>
    public async Task<SellerProfile?> GetSellerAsync(string username, CancellationToken ct)
    {
        if (await sellers.GetByUsernameAsync(username, ct) is not { } seller)
        {
            return null;
        }

        var counts = await db.Set<Listing>().AsNoTracking()
            .Where(l => l.SellerId == seller.Id && (l.Status == ListingStatus.Active || l.Status == ListingStatus.Sold))
            .GroupBy(l => l.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var province = seller.ProvinceCode is null ? null
            : (await catalog.GetProvincesAsync(ct)).FirstOrDefault(p => p.Code == seller.ProvinceCode)?.Name;

        return new SellerProfile(
            seller.DisplayName, seller.Username, seller.AvatarUrl, seller.Bio, province,
            seller.PhoneVerified, seller.IsFoundingSeller, seller.JoinedAt,
            counts.FirstOrDefault(c => c.Status == ListingStatus.Active)?.Count ?? 0,
            counts.FirstOrDefault(c => c.Status == ListingStatus.Sold)?.Count ?? 0,
            seller.IsNewAccount(clock.GetUtcNow()) || !seller.PhoneVerified ? "strong" : "normal");
    }

    public Task<Guid?> SellerOfActiveAsync(long seq, CancellationToken ct) =>
        db.Set<Listing>().AsNoTracking()
            .Where(l => l.Seq == seq && l.Status == ListingStatus.Active)
            .Select(l => (Guid?)l.SellerId)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Trả SĐT/Zalo người bán của 1 tin đang hiển thị (null: tin không tồn tại / không còn "Đang hiển thị" / người bán bị khoá)
    /// và đếm 1 lượt liên hệ cho "HOT hôm nay" — mỗi khách 1 lần / tin / 6 giờ, cùng cách chống đếm trùng với lượt xem.
    /// Việc có bắt đăng nhập hay không do endpoint quyết định theo cấu hình contact.require_login.
    /// </summary>
    public async Task<ContactInfo?> RevealContactAsync(long seq, string visitorKey, CancellationToken ct)
    {
        var sellerId = await db.Set<Listing>().AsNoTracking()
            .Where(l => l.Seq == seq && l.Status == ListingStatus.Active)
            .Select(l => (Guid?)l.SellerId)
            .FirstOrDefaultAsync(ct);
        if (sellerId is null || await sellers.GetContactAsync(sellerId.Value, ct) is not { } contact)
        {
            return null;
        }

        // Chế độ chỉ shop: người bán là Tủ Xinh → nút Gọi/Zalo dùng số của shop (Cấu hình), không dùng số tài khoản đã đăng tin.
        var result = new ContactInfo(contact.Phone, contact.ZaloUrl);
        if (await settings.GetAsync(SettingKeys.PostingMode, PostingModes.Staff, ct) == PostingModes.Staff
            && ShopZalo.Contact(
                await settings.GetAsync(SettingKeys.ShopPhone, string.Empty, ct),
                await settings.GetAsync(SettingKeys.ShopZalo, string.Empty, ct)) is { } shop)
        {
            result = new ContactInfo(shop.Phone, shop.ZaloUrl);
        }

        var key = $"contact:{seq}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(visitorKey)))[..16]}";
        if (!memory.TryGetValue(key, out _))
        {
            memory.Set(key, true, TimeSpan.FromHours(6));
            var hour = clock.GetUtcNow();
            hour = new DateTimeOffset(hour.Year, hour.Month, hour.Day, hour.Hour, 0, 0, TimeSpan.Zero);
            await db.Database.ExecuteSqlRawAsync(
                """
                WITH target AS (
                    UPDATE listings.listings SET contact_count = contact_count + 1
                    WHERE seq = @seq AND status = 'Active'
                    RETURNING id
                )
                INSERT INTO listings.listing_activity_hourly (listing_id, hour_start, views, favorites, contacts)
                SELECT id, @hour, 0, 0, 1 FROM target
                ON CONFLICT (listing_id, hour_start) DO UPDATE SET contacts = listing_activity_hourly.contacts + 1
                """,
                [new NpgsqlParameter("seq", seq), new NpgsqlParameter("hour", hour)],
                ct);
        }

        return result;
    }

    /// <summary>
    /// Ghi lượt xem: mỗi khách chỉ tính 1 lần / tin / 6 giờ. Khoá khách là hash(IP + trình duyệt), chỉ nằm trong RAM, không lưu DB.
    /// Khi chạy nhiều server, đổi IMemoryCache sang Redis để chống đếm trùng giữa các máy.
    /// </summary>
    public async Task<bool> RecordViewAsync(long seq, string? ip, string? userAgent, CancellationToken ct)
    {
        var visitor = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{ip}|{userAgent}")))[..16];
        var key = $"view:{seq}:{visitor}";
        if (memory.TryGetValue(key, out _))
        {
            return false;
        }

        memory.Set(key, true, TimeSpan.FromHours(6));

        var hour = clock.GetUtcNow();
        hour = new DateTimeOffset(hour.Year, hour.Month, hour.Day, hour.Hour, 0, 0, TimeSpan.Zero);
        var affected = await db.Database.ExecuteSqlRawAsync(
            """
            WITH target AS (
                UPDATE listings.listings SET view_count = view_count + 1
                WHERE seq = @seq AND status = 'Active'
                RETURNING id
            )
            INSERT INTO listings.listing_activity_hourly (listing_id, hour_start, views, favorites, contacts)
            SELECT id, @hour, 1, 0, 0 FROM target
            ON CONFLICT (listing_id, hour_start) DO UPDATE SET views = listing_activity_hourly.views + 1
            """,
            [new NpgsqlParameter("seq", seq), new NpgsqlParameter("hour", hour)],
            ct);
        return affected > 0;
    }

    private static List<ListingAttributeValue> ReadAttributes(string json, IReadOnlyList<AttributeDto> definitions)
    {
        var result = new List<ListingAttributeValue>();
        using var doc = JsonDocument.Parse(json);
        foreach (var def in definitions)
        {
            if (!doc.RootElement.TryGetProperty(def.Code, out var value))
            {
                continue;
            }

            var values = value.ValueKind switch
            {
                JsonValueKind.Array => value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => def.LabelOf(v.GetString())!).ToList(),
                JsonValueKind.String => [def.LabelOf(value.GetString())!],
                JsonValueKind.Number => [value.GetDecimal().ToString("0.##", CultureInfo.InvariantCulture)],
                _ => new List<string>(),
            };

            if (values.Count > 0)
            {
                result.Add(new ListingAttributeValue(def.Code, def.Name, def.Group, def.Unit, values));
            }
        }

        return result;
    }
}

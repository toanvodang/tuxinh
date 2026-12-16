using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Listings.Application;

/// <summary>Trình duyệt báo 1 lượt tìm kiếm (mục 8): từ khoá, có ra tin nào không, có kèm bộ lọc khác không.</summary>
public sealed record SearchEventRequest(string? Q, bool HasResults, bool Filtered);

/// <summary>
/// Đếm từ khoá tìm kiếm cho dashboard (mục 7.5). Trang kết quả được cache (CDN/ISR) nên API không thấy hết lượt tìm —
/// trình duyệt gửi beacon sau khi hiện trang kết quả, giống lượt xem tin. Mỗi khách chỉ tính 1 lần / từ khoá / 30 phút
/// (khoá khách chỉ nằm trong RAM). Không lưu ai tìm gì.
/// </summary>
internal sealed class SearchTermRecorder(AppDbContext db, IMemoryCache memory, TimeProvider clock)
{
    public const int MaxLength = 80;

    public async Task RecordAsync(SearchEventRequest body, string visitorKey, CancellationToken ct)
    {
        var display = Clean(body.Q);
        var key = VietnameseText.Normalize(display);
        if (key.Length < 2)
        {
            return;
        }

        if (key.Length > MaxLength)
        {
            key = key[..MaxLength].TrimEnd();
        }

        var visitor = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(visitorKey)))[..16];
        var cacheKey = $"search:{visitor}:{key}";
        if (memory.TryGetValue(cacheKey, out _))
        {
            return;
        }

        memory.Set(cacheKey, true, TimeSpan.FromMinutes(30));

        // "Không ra kết quả" chỉ tính khi tìm thuần từ khoá: có thêm bộ lọc (size, giá...) mà không ra tin thì lỗi ở bộ lọc, không phải thiếu hàng.
        var zero = !body.HasResults && !body.Filtered ? 1 : 0;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO listings.search_terms_daily (day, term_key, term, searches, zero_results)
            VALUES (@day, @key, @term, 1, @zero)
            ON CONFLICT (day, term_key) DO UPDATE SET
                searches = search_terms_daily.searches + 1,
                zero_results = search_terms_daily.zero_results + EXCLUDED.zero_results,
                -- Hiển thị cách gõ có dấu nếu đã có người gõ như vậy ("váy hoa nhí" thay vì "vay hoa nhi").
                term = CASE WHEN EXCLUDED.term <> EXCLUDED.term_key OR search_terms_daily.term = search_terms_daily.term_key
                            THEN EXCLUDED.term ELSE search_terms_daily.term END
            """,
            [
                new NpgsqlParameter("day", StatsService.VietnamToday(clock)),
                new NpgsqlParameter("key", key),
                new NpgsqlParameter("term", display),
                new NpgsqlParameter("zero", zero),
            ],
            ct);
    }

    /// <summary>Chữ thường, gộp khoảng trắng, bỏ ký tự điều khiển, dạng Unicode NFC (gõ telex/VNI cho ra cùng 1 chuỗi).</summary>
    private static string Clean(string? q)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(q.Length, MaxLength));
        var lastSpace = true;
        foreach (var ch in q.Normalize(NormalizationForm.FormC))
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                if (!lastSpace)
                {
                    sb.Append(' ');
                }

                lastSpace = true;
                continue;
            }

            sb.Append(char.ToLowerInvariant(ch));
            lastSpace = false;
            if (sb.Length >= MaxLength)
            {
                break;
            }
        }

        return sb.ToString().TrimEnd();
    }
}

/// <summary>Trình duyệt báo bắt đầu 1 lượt truy cập: có phải lần đầu trong ngày (giờ VN) / lần đầu từ trước tới nay không.</summary>
public sealed record VisitEventRequest(bool FirstToday, bool FirstEver);

/// <summary>
/// Đếm lượt truy cập theo giờ để xem khách vào web lúc nào (dashboard thống kê). Trang được cache (CDN/ISR) nên API không thấy
/// hết lượt vào — trình duyệt tự gửi beacon khi bắt đầu lượt truy cập. Bỏ qua bot tự khai trong User-Agent. Không lưu ai vào.
/// </summary>
internal sealed class SiteVisitRecorder(AppDbContext db, TimeProvider clock)
{
    // Bot chạy JS (Googlebot, công cụ đo tốc độ) tự khai trong User-Agent. Trình duyệt trong app Zalo/Facebook là người thật — không chặn.
    private static readonly string[] BotMarkers = ["bot", "crawl", "spider", "slurp", "headless", "lighthouse", "pagespeed"];

    public static bool IsBot(string? userAgent) =>
        string.IsNullOrWhiteSpace(userAgent) || BotMarkers.Any(m => userAgent.Contains(m, StringComparison.OrdinalIgnoreCase));

    public async Task RecordAsync(VisitEventRequest body, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        var visitor = body.FirstToday || body.FirstEver ? 1 : 0;
        var fresh = body.FirstEver ? 1 : 0;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO listings.site_visits_hourly (hour_start, visits, visitors, new_visitors)
            VALUES (@hour, 1, @visitor, @fresh)
            ON CONFLICT (hour_start) DO UPDATE SET
                visits = site_visits_hourly.visits + 1,
                visitors = site_visits_hourly.visitors + EXCLUDED.visitors,
                new_visitors = site_visits_hourly.new_visitors + EXCLUDED.new_visitors
            """,
            [new NpgsqlParameter("hour", hour), new NpgsqlParameter("visitor", visitor), new NpgsqlParameter("fresh", fresh)],
            ct);
    }
}

public static class StatsUnits
{
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";
}

public sealed class StatsRow
{
    /// <summary>Ngày đầu kỳ (giờ VN): ngày / thứ Hai đầu tuần / ngày 1 của tháng.</summary>
    public DateOnly Period { get; set; }
    public int NewUsers { get; set; }

    /// <summary>Số tài khoản có tin được duyệt lần đầu hoặc có làm mới tin trong kỳ.</summary>
    public int ActiveSellers { get; set; }

    /// <summary>Số tin được duyệt (hiển thị lần đầu) trong kỳ.</summary>
    public int NewListings { get; set; }
    public int Bumps { get; set; }
    public int BumpSellers { get; set; }
    public int Views { get; set; }
    public int Favorites { get; set; }
    public int Contacts { get; set; }
    public int Reports { get; set; }

    /// <summary>Ước tính số tin có lúc đang hiển thị trong kỳ (mẫu số của "lượt liên hệ / tin").</summary>
    public int VisibleListings { get; set; }

    /// <summary>Người bán có tin đầu tiên trong kỳ.</summary>
    public int FirstTimeSellers { get; set; }

    /// <summary>... trong đó đã đăng tin thứ 2 trong 30 ngày sau tin đầu.</summary>
    public int ReturningSellers { get; set; }

    /// <summary>... trong đó chưa đủ 30 ngày để kết luận (tỷ lệ còn tăng).</summary>
    public int SellersStillOpen { get; set; }

    /// <summary>Lượt truy cập web (phiên) bắt đầu trong kỳ.</summary>
    public int Visits { get; set; }

    /// <summary>Người truy cập: cộng số trình duyệt khác nhau của từng ngày (kỳ tuần/tháng: 1 người vào 3 ngày tính 3).</summary>
    public int Visitors { get; set; }

    /// <summary>Trình duyệt vào web lần đầu tiên trong kỳ.</summary>
    public int NewVisitors { get; set; }
}

/// <summary>Lượt truy cập theo thứ (1 = thứ Hai … 7 = Chủ nhật) và giờ (0–23) giờ VN, cộng cả khoảng đang xem.</summary>
public sealed record StatsVisitCell(int Weekday, int Hour, int Visits);

public sealed record StatsTotals(int ActiveSellers, int BumpSellers, int VisibleListings);

public sealed record StatsTopItem(string Key, string Name, int NewListings, int Views, int Contacts);

public sealed record StatsTerm(string Term, int Searches, int ZeroResults);

public sealed record StatsReport(
    string Unit,
    DateOnly From,
    DateOnly To,
    DateTimeOffset GeneratedAt,
    int PendingNow,
    IReadOnlyList<StatsRow> Rows,
    StatsTotals Totals,
    IReadOnlyList<StatsTopItem> TopCategories,
    IReadOnlyList<StatsTopItem> TopProvinces,
    IReadOnlyList<StatsTerm> TopTerms,
    IReadOnlyList<StatsTerm> ZeroResultTerms,
    IReadOnlyList<StatsVisitCell> VisitsByHour);

/// <summary>
/// Dashboard thống kê (mục 7.5 + bảng chỉ số mục 8). Mọi kỳ tính theo giờ Việt Nam; tuần bắt đầu thứ Hai.
/// Số liệu lấy thẳng từ bảng nghiệp vụ (không có bảng tổng hợp riêng) — đủ nhanh cho giai đoạn 1; khi dữ liệu lớn thì
/// chuyển sang bảng gom theo ngày do job ghi.
/// </summary>
internal sealed class StatsService(AppDbContext db, ICatalogReader catalog, IUserStats userStats, TimeProvider clock)
{
    private const string Tz = "Asia/Ho_Chi_Minh";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static DateOnly VietnamToday(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(VietnamOffset).DateTime);

    public async Task<IResult> GetAsync(string? unit, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        unit ??= StatsUnits.Day;
        var today = VietnamToday(clock);
        var (maxBuckets, defaultBuckets) = unit switch
        {
            StatsUnits.Day => (366, 30),
            StatsUnits.Week => (156, 12),
            StatsUnits.Month => (60, 12),
            _ => (0, 0),
        };
        if (maxBuckets == 0)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["unit"] = ["Kỳ thống kê: day, week hoặc month."] });
        }

        var end = Align(unit, to ?? today);
        var start = Align(unit, from ?? Step(unit, end, -(defaultBuckets - 1)));
        if (start > end)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["from"] = ["Ngày bắt đầu phải trước ngày kết thúc."] });
        }

        var buckets = 0;
        for (var d = start; d <= end && buckets <= maxBuckets; d = Step(unit, d, 1))
        {
            buckets++;
        }

        if (buckets > maxBuckets)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["from"] = [$"Tối đa {maxBuckets} kỳ mỗi lần xem."] });
        }

        var endExclusive = Step(unit, end, 1);
        return TypedResults.Ok(await BuildAsync(unit, start, endExclusive, ct));
    }

    private async Task<StatsReport> BuildAsync(string unit, DateOnly from, DateOnly toExclusive, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        NpgsqlParameter[] Params() =>
        [
            new("unit", unit),
            new("from", from),
            new("to", toExclusive),
            new("tz", Tz),
            new("now", now),
        ];

        var rows = await db.Database.SqlQueryRaw<StatsRow>(RowsSql, Params()).ToListAsync(ct);
        var newUsers = await userStats.NewUsersAsync(unit, from, toExclusive, ct);
        foreach (var row in rows)
        {
            row.NewUsers = newUsers.GetValueOrDefault(row.Period);
        }

        var totals = (await db.Database.SqlQueryRaw<TotalsRaw>(TotalsSql, Params()).ToListAsync(ct)).Single();
        var pending = await db.Set<Listing>().CountAsync(l => l.Status == ListingStatus.Pending, ct);

        var categories = await TopAsync("category_id", Params(), ct);
        var categoryItems = new List<StatsTopItem>();
        foreach (var c in categories)
        {
            var detail = Guid.TryParse(c.Key, out var id) ? await catalog.GetCategoryAsync(id, ct) : null;
            var name = detail is null ? c.Key : string.Join(" › ", detail.Breadcrumb.Select(b => b.Name));
            categoryItems.Add(new StatsTopItem(c.Key, name, c.NewListings, c.Views, c.Contacts));
        }

        var provinces = (await catalog.GetProvincesAsync(ct)).ToDictionary(p => p.Code, p => p.Name);
        var provinceItems = (await TopAsync("province_code", Params(), ct))
            .Select(p => new StatsTopItem(p.Key, provinces.GetValueOrDefault(p.Key) ?? p.Key, p.NewListings, p.Views, p.Contacts))
            .ToList();

        var terms = await db.Database.SqlQueryRaw<TermRaw>(
            """
            SELECT term_key AS term_key, (array_agg(term ORDER BY day DESC))[1] AS term,
                   sum(searches)::int AS searches, sum(zero_results)::int AS zero_results
            FROM listings.search_terms_daily
            WHERE day >= @from AND day < @to
            GROUP BY term_key
            """,
            new NpgsqlParameter("from", from), new NpgsqlParameter("to", toExclusive))
            .ToListAsync(ct);

        var visitCells = await db.Database.SqlQueryRaw<VisitCellRaw>(
            """
            SELECT extract(isodow FROM hour_start AT TIME ZONE @tz)::int AS weekday,
                   extract(hour FROM hour_start AT TIME ZONE @tz)::int AS hour,
                   sum(visits)::int AS visits
            FROM listings.site_visits_hourly
            WHERE hour_start >= @from::timestamp AT TIME ZONE @tz AND hour_start < @to::timestamp AT TIME ZONE @tz
            GROUP BY 1, 2
            ORDER BY 1, 2
            """,
            new NpgsqlParameter("from", from), new NpgsqlParameter("to", toExclusive), new NpgsqlParameter("tz", Tz))
            .ToListAsync(ct);

        return new StatsReport(
            unit,
            from,
            toExclusive.AddDays(-1),
            now,
            pending,
            rows,
            new StatsTotals(totals.ActiveSellers, totals.BumpSellers, totals.VisibleListings),
            categoryItems,
            provinceItems,
            terms.OrderByDescending(t => t.Searches).ThenBy(t => t.Term, StringComparer.Ordinal).Take(20)
                .Select(t => new StatsTerm(t.Term, t.Searches, t.ZeroResults)).ToList(),
            terms.Where(t => t.ZeroResults > 0).OrderByDescending(t => t.ZeroResults).ThenBy(t => t.Term, StringComparer.Ordinal).Take(20)
                .Select(t => new StatsTerm(t.Term, t.Searches, t.ZeroResults)).ToList(),
            visitCells.Select(c => new StatsVisitCell(c.Weekday, c.Hour, c.Visits)).ToList());
    }

    /// <summary>Top 10 theo tin mới trong kỳ, rồi lượt liên hệ. <paramref name="column"/> chỉ nhận tên cột cố định trong code.</summary>
    private async Task<List<TopRaw>> TopAsync(string column, NpgsqlParameter[] parameters, CancellationToken ct)
    {
        if (column is not ("category_id" or "province_code"))
        {
            throw new ArgumentOutOfRangeException(nameof(column));
        }

        var sql = $"""
            WITH r AS (
                SELECT @from::timestamp AT TIME ZONE @tz AS lo, @to::timestamp AT TIME ZONE @tz AS hi
            ), fresh AS (
                SELECT l.{column}::text AS k, count(*) AS n
                FROM listings.listings l, r
                WHERE l.published_at >= r.lo AND l.published_at < r.hi
                GROUP BY 1
            ), act AS (
                SELECT l.{column}::text AS k, sum(a.views) AS views, sum(a.contacts) AS contacts
                FROM listings.listing_activity_hourly a
                JOIN listings.listings l ON l.id = a.listing_id
                CROSS JOIN r
                WHERE a.hour_start >= r.lo AND a.hour_start < r.hi
                GROUP BY 1
            )
            SELECT coalesce(fresh.k, act.k) AS key,
                   coalesce(fresh.n, 0)::int AS new_listings,
                   coalesce(act.views, 0)::int AS views,
                   coalesce(act.contacts, 0)::int AS contacts
            FROM fresh FULL JOIN act ON act.k = fresh.k
            ORDER BY 2 DESC, 4 DESC, 3 DESC, 1
            LIMIT 10
            """;
        return await db.Database.SqlQueryRaw<TopRaw>(sql, parameters).ToListAsync(ct);
    }

    private static DateOnly Align(string unit, DateOnly d) => unit switch
    {
        StatsUnits.Week => d.AddDays(-(((int)d.DayOfWeek + 6) % 7)),
        StatsUnits.Month => new DateOnly(d.Year, d.Month, 1),
        _ => d,
    };

    private static DateOnly Step(string unit, DateOnly d, int n) => unit switch
    {
        StatsUnits.Week => d.AddDays(7 * n),
        StatsUnits.Month => d.AddMonths(n),
        _ => d.AddDays(n),
    };

    // Mốc kỳ = date_trunc theo giờ VN. "Tin đang hiển thị trong kỳ" là ước tính: chưa có lịch sử trạng thái theo thời gian,
    // nên lấy thời điểm rời trạng thái hiển thị = sold_at / deleted_at / updated_at (tin đang Active thì chưa rời).
    private const string Bucket = "date_trunc(@unit, {0} AT TIME ZONE @tz)::date";

    private static readonly string RowsSql = $"""
        WITH r AS (
            SELECT @from::timestamp AT TIME ZONE @tz AS lo, @to::timestamp AT TIME ZONE @tz AS hi
        ), b AS (
            SELECT g::date AS period
            FROM generate_series(@from::timestamp, @to::timestamp - interval '1 day', ('1 ' || @unit)::interval) g
        ), pub AS (
            SELECT {string.Format(CultureInfo.InvariantCulture, Bucket, "l.published_at")} AS period, l.seller_id
            FROM listings.listings l, r
            WHERE l.published_at >= r.lo AND l.published_at < r.hi
        ), bump AS (
            SELECT {string.Format(CultureInfo.InvariantCulture, Bucket, "x.at")} AS period, x.user_id
            FROM listings.listing_bumps x, r
            WHERE x.at >= r.lo AND x.at < r.hi
        ), pub_n AS (
            SELECT period, count(*) AS n FROM pub GROUP BY 1
        ), bump_n AS (
            SELECT period, count(*) AS n, count(DISTINCT user_id) AS sellers FROM bump GROUP BY 1
        ), active AS (
            SELECT period, count(DISTINCT seller_id) AS n
            FROM (SELECT period, seller_id FROM pub UNION ALL SELECT period, user_id FROM bump) s
            GROUP BY 1
        ), act AS (
            SELECT {string.Format(CultureInfo.InvariantCulture, Bucket, "a.hour_start")} AS period,
                   sum(a.views) AS views, sum(a.favorites) AS favorites, sum(a.contacts) AS contacts
            FROM listings.listing_activity_hourly a, r
            WHERE a.hour_start >= r.lo AND a.hour_start < r.hi
            GROUP BY 1
        ), rep AS (
            SELECT {string.Format(CultureInfo.InvariantCulture, Bucket, "p.created_at")} AS period, count(*) AS n
            FROM listings.reports p, r
            WHERE p.created_at >= r.lo AND p.created_at < r.hi
            GROUP BY 1
        ), first_pub AS (
            SELECT seller_id, min(published_at) AS first_at
            FROM listings.listings
            WHERE published_at IS NOT NULL
            GROUP BY seller_id
        ), cohort AS (
            SELECT {string.Format(CultureInfo.InvariantCulture, Bucket, "f.first_at")} AS period,
                   count(*) AS n,
                   count(*) FILTER (WHERE EXISTS (
                       SELECT 1 FROM listings.listings l2
                       WHERE l2.seller_id = f.seller_id AND l2.published_at > f.first_at
                         AND l2.published_at <= f.first_at + interval '30 days')) AS returned,
                   count(*) FILTER (WHERE f.first_at + interval '30 days' > @now) AS still_open
            FROM first_pub f, r
            WHERE f.first_at >= r.lo AND f.first_at < r.hi
            GROUP BY 1
        ), visit AS (
            SELECT {string.Format(CultureInfo.InvariantCulture, Bucket, "v.hour_start")} AS period,
                   sum(v.visits) AS visits, sum(v.visitors) AS visitors, sum(v.new_visitors) AS new_visitors
            FROM listings.site_visits_hourly v, r
            WHERE v.hour_start >= r.lo AND v.hour_start < r.hi
            GROUP BY 1
        ), vis AS (
            SELECT b.period, count(l.id) AS n
            FROM b
            JOIN listings.listings l
              ON l.published_at IS NOT NULL
             AND l.published_at < ((b.period + ('1 ' || @unit)::interval)::timestamp AT TIME ZONE @tz)
             AND (CASE l.status
                      WHEN 'Active' THEN 'infinity'::timestamptz
                      WHEN 'Sold' THEN coalesce(l.sold_at, l.updated_at)
                      WHEN 'Deleted' THEN coalesce(l.deleted_at, l.updated_at)
                      ELSE l.updated_at
                  END) >= (b.period::timestamp AT TIME ZONE @tz)
            GROUP BY b.period
        )
        SELECT b.period AS period,
               0 AS new_users,
               coalesce(active.n, 0)::int AS active_sellers,
               coalesce(pub_n.n, 0)::int AS new_listings,
               coalesce(bump_n.n, 0)::int AS bumps,
               coalesce(bump_n.sellers, 0)::int AS bump_sellers,
               coalesce(act.views, 0)::int AS views,
               coalesce(act.favorites, 0)::int AS favorites,
               coalesce(act.contacts, 0)::int AS contacts,
               coalesce(rep.n, 0)::int AS reports,
               coalesce(vis.n, 0)::int AS visible_listings,
               coalesce(cohort.n, 0)::int AS first_time_sellers,
               coalesce(cohort.returned, 0)::int AS returning_sellers,
               coalesce(cohort.still_open, 0)::int AS sellers_still_open,
               coalesce(visit.visits, 0)::int AS visits,
               coalesce(visit.visitors, 0)::int AS visitors,
               coalesce(visit.new_visitors, 0)::int AS new_visitors
        FROM b
        LEFT JOIN pub_n USING (period)
        LEFT JOIN bump_n USING (period)
        LEFT JOIN active USING (period)
        LEFT JOIN act USING (period)
        LEFT JOIN rep USING (period)
        LEFT JOIN cohort USING (period)
        LEFT JOIN vis USING (period)
        LEFT JOIN visit USING (period)
        ORDER BY b.period
        """;

    // Cả khoảng: số người / số tin KHÔNG cộng dồn được từ từng kỳ (1 người hoạt động nhiều tuần chỉ tính 1).
    private const string TotalsSql = """
        WITH r AS (
            SELECT @from::timestamp AT TIME ZONE @tz AS lo, @to::timestamp AT TIME ZONE @tz AS hi
        )
        SELECT
            (SELECT count(DISTINCT s) FROM (
                SELECT l.seller_id AS s FROM listings.listings l, r WHERE l.published_at >= r.lo AND l.published_at < r.hi
                UNION ALL
                SELECT x.user_id FROM listings.listing_bumps x, r WHERE x.at >= r.lo AND x.at < r.hi) u)::int AS active_sellers,
            (SELECT count(DISTINCT x.user_id) FROM listings.listing_bumps x, r WHERE x.at >= r.lo AND x.at < r.hi)::int AS bump_sellers,
            (SELECT count(*) FROM listings.listings l, r
              WHERE l.published_at IS NOT NULL AND l.published_at < r.hi
                AND (CASE l.status
                         WHEN 'Active' THEN 'infinity'::timestamptz
                         WHEN 'Sold' THEN coalesce(l.sold_at, l.updated_at)
                         WHEN 'Deleted' THEN coalesce(l.deleted_at, l.updated_at)
                         ELSE l.updated_at
                     END) >= r.lo)::int AS visible_listings
        """;

    private sealed class TotalsRaw
    {
        public int ActiveSellers { get; set; }
        public int BumpSellers { get; set; }
        public int VisibleListings { get; set; }
    }

    private sealed class TopRaw
    {
        public string Key { get; set; } = string.Empty;
        public int NewListings { get; set; }
        public int Views { get; set; }
        public int Contacts { get; set; }
    }

    private sealed class VisitCellRaw
    {
        public int Weekday { get; set; }
        public int Hour { get; set; }
        public int Visits { get; set; }
    }

    private sealed class TermRaw
    {
        public string TermKey { get; set; } = string.Empty;
        public string Term { get; set; } = string.Empty;
        public int Searches { get; set; }
        public int ZeroResults { get; set; }
    }
}

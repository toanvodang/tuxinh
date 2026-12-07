using System.Globalization;
using System.Text.RegularExpressions;
using Hangfire;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Npgsql;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Listings.Application;

/// <summary>Trang kết quả. Fuzzy = tìm đúng từ khoá không ra tin nên đang hiện kết quả gần đúng (chỉ 1 trang).</summary>
public sealed record ListingSearchPage(IReadOnlyList<ListingCard> Items, string? NextCursor, bool Fuzzy);

/// <summary>"Xem N tin" trước khi áp dụng bộ lọc. Capped: còn nhiều hơn Count.</summary>
public sealed record ListingCountResult(int Count, bool Capped, bool Fuzzy);

/// <summary>Gợi ý khi gõ (mục 3.3). Kind: category (mở thẳng danh mục) | term (tìm từ khoá này).</summary>
public sealed record SearchSuggestion(string Text, string Kind, string? Url);

/// <summary>Tìm đúng trước; không ra tin nào thì tìm gần đúng (chịu lỗi gõ). Dùng chung cho danh sách và đếm.</summary>
internal sealed class ListingSearchRunner(IListingSearch search)
{
    public const int CountCap = 1000;

    public async Task<ListingSearchPage> SearchAsync(ListingSearchQuery query, CancellationToken ct)
    {
        var page = await search.SearchAsync(query, ct);
        if (page.Items.Count == 0 && CanFallBack(query))
        {
            var fuzzy = await search.SearchAsync(query with { Fuzzy = true }, ct);
            return new ListingSearchPage(fuzzy.Items, null, fuzzy.Items.Count > 0);
        }

        return new ListingSearchPage(page.Items, page.NextCursor, query.Fuzzy);
    }

    public async Task<ListingCountResult> CountAsync(ListingSearchQuery query, CancellationToken ct)
    {
        var count = await search.CountAsync(query, CountCap, ct);
        var fuzzy = query.Fuzzy;
        if (count == 0 && CanFallBack(query))
        {
            count = Math.Min(await search.CountAsync(query with { Fuzzy = true }, CountCap, ct), query.Limit);
            fuzzy = count > 0;
        }

        return new ListingCountResult(Math.Min(count, CountCap), count > CountCap, fuzzy);
    }

    private static bool CanFallBack(ListingSearchQuery q) =>
        !q.Fuzzy && q.Cursor is null && VietnameseText.Normalize(q.Text).Length >= 3;
}

/// <summary>
/// Gợi ý từ khoá khi gõ (mục 3.3): danh mục khớp tên + từ khoá người khác hay tìm (có ra tin).
/// Từ khoá chỉ được gợi ý khi đã có ít nhất <see cref="MinSearches"/> lượt tìm ra tin, không chứa từ khoá cấm hay dãy số dài
/// (SĐT) — không để một người gõ bậy mà hiện cho mọi người.
/// </summary>
internal sealed partial class SearchSuggestService(AppDbContext db, ICatalogReader catalog, ContentScreening screening, IMemoryCache memory, TimeProvider clock)
{
    private const int MinSearches = 3;
    private const int MaxItems = 8;

    public async Task<IReadOnlyList<SearchSuggestion>> SuggestAsync(string? q, CancellationToken ct)
    {
        var key = VietnameseText.Normalize(q);
        if (key.Length is 0 or > 50)
        {
            return [];
        }

        return await memory.GetOrCreateAsync($"suggest:{key}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            e.Size = 1;
            return await BuildAsync(key, ct);
        }) ?? [];
    }

    private async Task<IReadOnlyList<SearchSuggestion>> BuildAsync(string key, CancellationToken ct)
    {
        bool Match(string text)
        {
            var n = VietnameseText.Normalize(text);
            return n.StartsWith(key, StringComparison.Ordinal) || (key.Length >= 2 && n.Contains($" {key}", StringComparison.Ordinal))
                || (key.Length >= 3 && n.Contains(key, StringComparison.Ordinal));
        }

        var result = new List<SearchSuggestion>();

        // Danh mục: "dam" → Đầm, Đầm dự tiệc... (cấp 2 hiện kèm cấp 1: "Đầm dự tiệc · Đầm").
        foreach (var parent in await catalog.GetCategoryTreeAsync(ct))
        {
            if (Match(parent.Name))
            {
                result.Add(new SearchSuggestion(parent.Name, "category", $"/c/{parent.Slug}"));
            }

            foreach (var child in parent.Children)
            {
                if (Match(child.Name))
                {
                    result.Add(new SearchSuggestion($"{child.Name} · {parent.Name}", "category", $"/c/{parent.Slug}/{child.Slug}"));
                }
            }
        }

        result = result.Take(3).ToList();

        var escaped = key.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        var since = DateOnly.FromDateTime(clock.GetUtcNow().AddDays(-60).UtcDateTime);
        var terms = await db.Database.SqlQueryRaw<string>(
            """
            SELECT (array_agg(term ORDER BY day DESC))[1] AS "Value"
            FROM listings.search_terms_daily
            WHERE day >= @since AND (term_key LIKE @prefix OR term_key LIKE @inner)
            GROUP BY term_key
            HAVING sum(searches) >= @min AND sum(searches) > sum(zero_results)
            ORDER BY sum(searches) DESC, term_key
            LIMIT 15
            """,
            new NpgsqlParameter("since", since),
            new NpgsqlParameter("prefix", $"{escaped}%"),
            new NpgsqlParameter("inner", $"% {escaped}%"),
            new NpgsqlParameter("min", MinSearches))
            .ToListAsync(ct);

        // Thương hiệu admin đã khai báo: luôn gợi ý được, kể cả khi chưa ai tìm.
        var lookup = await catalog.GetAttributeLookupAsync(ct);
        var brands = lookup.TryGetValue("brand", out var brand) ? brand.Options.Select(o => o.Label).Where(Match) : [];

        var seen = new HashSet<string>(result.Select(r => VietnameseText.Normalize(r.Text)));
        foreach (var term in terms.Concat(brands))
        {
            if (result.Count >= MaxItems)
            {
                break;
            }

            if (!seen.Add(VietnameseText.Normalize(term)) || LongNumber().IsMatch(term) || (await screening.TestAsync(term, ct)).Count > 0)
            {
                continue;
            }

            result.Add(new SearchSuggestion(term, "term", null));
        }

        return result;
    }

    [GeneratedRegex(@"\d{6,}")]
    private static partial Regex LongNumber();
}

public sealed record SaveSearchRequest(string? Name, string? WebUrl, string? ApiQuery);

public sealed record UpdateSavedSearchRequest(string? Name, bool? Notify);

public sealed record SavedSearchDto(long Id, string Name, string Url, string ApiQuery, bool Notify, DateTimeOffset CreatedAt, DateTimeOffset? LastNotifiedAt);

/// <summary>Tìm kiếm đã lưu (mục 3.5) của người dùng đang đăng nhập.</summary>
internal sealed partial class SavedSearchService(AppDbContext db, ListingQueryParser parser, TimeProvider clock)
{
    public const int MaxPerUser = 20;

    /// <summary>Tham số API được lưu. Bỏ phân trang / sắp xếp / limit — không phải "điều kiện tìm".</summary>
    private static readonly HashSet<string> Keys = ["q", "category", "province", "ward", "priceMin", "priceMax", "photos", "verified", "delivery", "freeship", "lat", "lng", "radiusKm"];

    public async Task<IReadOnlyList<SavedSearchDto>> ListAsync(Guid userId, CancellationToken ct) =>
        await db.Set<SavedSearch>().AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new SavedSearchDto(s.Id, s.Name, s.WebUrl, s.ApiQuery, s.Notify, s.CreatedAt, s.LastNotifiedAt))
            .ToListAsync(ct);

    public async Task<IResult> CreateAsync(Guid userId, SaveSearchRequest body, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var name = Collapse(body.Name);
        if (name.Length is 0 or > 80)
        {
            errors["name"] = ["Tên tìm kiếm: 1–80 ký tự."];
        }

        var webUrl = body.WebUrl?.Trim() ?? string.Empty;
        if (!WebUrlRegex().IsMatch(webUrl))
        {
            errors["webUrl"] = ["Chỉ lưu được trang tìm kiếm hoặc trang danh mục."];
        }

        var apiQuery = Canonical(body.ApiQuery);
        if (apiQuery.Length == 0)
        {
            errors["apiQuery"] = ["Hãy nhập từ khoá hoặc chọn bộ lọc trước khi lưu."];
        }
        else if (apiQuery.Length > 1000)
        {
            errors["apiQuery"] = ["Bộ lọc quá dài."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var (query, parseErrors, _) = await parser.ParseAsync(ToCollection(apiQuery), ct);
        if (query is null)
        {
            return TypedResults.ValidationProblem(parseErrors);
        }

        var existing = await db.Set<SavedSearch>().FirstOrDefaultAsync(s => s.UserId == userId && s.ApiQuery == apiQuery, ct);
        if (existing is not null)
        {
            return TypedResults.Ok(ToDto(existing));
        }

        if (await db.Set<SavedSearch>().CountAsync(s => s.UserId == userId, ct) >= MaxPerUser)
        {
            return TypedResults.Problem(
                title: $"Bạn đã lưu tối đa {MaxPerUser} tìm kiếm. Xoá bớt tìm kiếm cũ để lưu thêm.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = "limit" });
        }

        var saved = new SavedSearch(userId, name, webUrl, apiQuery, clock.GetUtcNow());
        db.Add(saved);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Bấm "Lưu" 2 lần cùng lúc: lần sau trả bản đã có.
            db.ChangeTracker.Clear();
            saved = await db.Set<SavedSearch>().AsNoTracking().FirstAsync(s => s.UserId == userId && s.ApiQuery == apiQuery, ct);
        }

        return TypedResults.Ok(ToDto(saved));
    }

    public async Task<IResult> UpdateAsync(Guid userId, long id, UpdateSavedSearchRequest body, CancellationToken ct)
    {
        var saved = await db.Set<SavedSearch>().FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId, ct);
        if (saved is null)
        {
            return TypedResults.NotFound();
        }

        if (body.Name is not null)
        {
            var name = Collapse(body.Name);
            if (name.Length is 0 or > 80)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Tên tìm kiếm: 1–80 ký tự."] });
            }

            saved.Name = name;
        }

        if (body.Notify is { } notify && notify != saved.Notify)
        {
            saved.Notify = notify;
            // Bật lại thông báo: chỉ báo tin mới từ lúc bật, không dồn tin của thời gian đã tắt.
            if (notify)
            {
                saved.CheckedAt = clock.GetUtcNow();
            }
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(ToDto(saved));
    }

    public async Task<IResult> DeleteAsync(Guid userId, long id, CancellationToken ct)
    {
        await db.Set<SavedSearch>().Where(s => s.Id == id && s.UserId == userId).ExecuteDeleteAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Chỉ giữ tham số điều kiện, sắp theo tên: cùng bộ lọc → cùng chuỗi (chặn lưu trùng).</summary>
    public static string Canonical(string? apiQuery)
    {
        if (string.IsNullOrWhiteSpace(apiQuery))
        {
            return string.Empty;
        }

        var pairs = QueryHelpers.ParseQuery(apiQuery.TrimStart('?'))
            .Where(kv => Keys.Contains(kv.Key) || kv.Key.StartsWith("a.", StringComparison.Ordinal) || kv.Key.StartsWith("r.", StringComparison.Ordinal))
            .Select(kv => (kv.Key, Value: string.Join(',', kv.Value.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()))))
            .Where(kv => kv.Value.Length > 0)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal);
        return string.Join('&', pairs.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
    }

    public static QueryCollection ToCollection(string apiQuery) =>
        new(QueryHelpers.ParseQuery(apiQuery).ToDictionary(kv => kv.Key, kv => (StringValues)kv.Value.ToString()));

    private static SavedSearchDto ToDto(SavedSearch s) => new(s.Id, s.Name, s.WebUrl, s.ApiQuery, s.Notify, s.CreatedAt, s.LastNotifiedAt);

    private static string Collapse(string? s) => string.Join(' ', (s ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"^/(tim-kiem|c/[a-z0-9-]{1,80}(/[a-z0-9-]{1,80}){0,2})(\?[^\s#]{0,500})?$")]
    private static partial Regex WebUrlRegex();
}

/// <summary>
/// Mỗi giờ: tìm tin mới hiển thị khớp từng tìm kiếm đã lưu còn bật thông báo → chuông + email (email gộp theo ngày do
/// NotificationDigestJob gửi, người dùng tắt được ở loại "Tìm kiếm đã lưu"). Bỏ tin của chính người lưu và người bị chặn.
/// </summary>
internal sealed class SavedSearchAlertJob(
    AppDbContext db,
    ListingQueryParser parser,
    IListingSearch search,
    IAccountNotifier notifier,
    IUserRelations relations,
    TimeProvider clock,
    ILogger<SavedSearchAlertJob> logger)
{
    private const int PerAlert = 10;

    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public async Task RunAsync(CancellationToken ct)
    {
        var notified = 0;
        long lastId = 0;
        while (true)
        {
            var batch = await db.Set<SavedSearch>()
                .Where(s => s.Notify && s.Id > lastId)
                .OrderBy(s => s.Id)
                .Take(200)
                .ToListAsync(ct);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var saved in batch)
            {
                if (await CheckAsync(saved, ct))
                {
                    notified++;
                }

                await db.SaveChangesAsync(ct);
            }

            lastId = batch[^1].Id;
            db.ChangeTracker.Clear();
        }

        logger.LogInformation("Saved-search alerts: {Count} searches had new listings", notified);
    }

    private async Task<bool> CheckAsync(SavedSearch saved, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var (query, _, _) = await parser.ParseAsync(SavedSearchService.ToCollection(saved.ApiQuery), ct);
        if (query is null)
        {
            // Danh mục / thuộc tính trong bộ lọc đã bị xoá: bỏ qua, người dùng vẫn thấy và xoá được.
            saved.CheckedAt = now;
            return false;
        }

        var page = await search.SearchAsync(query with
        {
            PublishedAfter = saved.CheckedAt,
            ExcludeSellerId = saved.UserId,
            Sort = ListingSorts.Newest,
            Cursor = null,
            Fuzzy = false,
            Limit = PerAlert,
        }, ct);
        saved.CheckedAt = now;

        var fresh = new List<ListingCard>();
        foreach (var sellerGroup in page.Items.GroupBy(i => i.SellerId))
        {
            if (!await relations.IsBlockedEitherWayAsync(saved.UserId, sellerGroup.Key, ct))
            {
                fresh.AddRange(sellerGroup);
            }
        }

        if (fresh.Count == 0)
        {
            return false;
        }

        var count = fresh.Count >= PerAlert && page.NextCursor is not null ? $"{PerAlert}+" : fresh.Count.ToString(CultureInfo.InvariantCulture);
        var titles = string.Join("; ", fresh.Take(3).Select(i => i.Title));
        await notifier.NotifyAsync(saved.UserId, NoticeCategories.SavedSearch,
            $"{count} tin mới khớp “{saved.Name}”",
            fresh.Count > 3 ? $"{titles}…" : titles,
            saved.WebUrl, ct);
        saved.LastNotifiedAt = now;
        return true;
    }
}

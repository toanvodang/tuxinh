using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Listings.Application;

/// <summary>Kết quả soát nội dung: từ bị chặn hẳn (không cho gửi) và lý do phải duyệt tay.</summary>
public sealed record ScreeningResult(IReadOnlyList<string> BlockedTerms, IReadOnlyList<string> ReviewFlags);

/// <summary>Thông tin tin đang gửi để soát. <paramref name="IsNewListing"/>: đăng mới (không phải sửa).</summary>
internal sealed record ScreeningInput(Guid SellerId, Guid CategoryId, string Title, string Description, decimal Price, bool IsNewListing);

public static class ReviewFlagCodes
{
    public const string Manual = "manual";
    public const string KeywordPrefix = "keyword:";
    public const string NewAccount = "new_account";
    public const string ContactInfo = "contact_info";
    public const string AbnormalPrice = "abnormal_price";
    public const string ReportedAccount = "reported_account";
}

/// <summary>
/// Soát tin trước khi hiển thị (mục 7.3).
/// - Chế độ "auto": không duyệt tay; "manual": mọi tin chờ duyệt; "hybrid": chỉ tin dính quy tắc (admin bật/tắt từng quy tắc).
/// - Từ khoá "chặn hẳn" luôn áp dụng ở mọi chế độ.
/// </summary>
internal sealed partial class ContentScreening(AppDbContext db, IAppSettings settings, IMemoryCache cache, TimeProvider clock)
{
    private const string KeywordsCacheKey = "moderation:keywords";
    private static readonly TimeSpan ReportedWindow = TimeSpan.FromDays(90);
    private const int MinPriceSamples = 10;

    public async Task<ScreeningResult> ScreenAsync(ScreeningInput input, CancellationToken ct)
    {
        var text = KeywordMatcher.Prepare($"{input.Title}\n{input.Description}");
        var keywords = await GetKeywordsAsync(ct);
        var hits = keywords.Where(k => KeywordMatcher.Matches(text, k.Normalized)).ToList();
        var blocked = hits.Where(k => k.Severity == KeywordSeverity.Block).Select(k => k.Phrase).ToList();

        var mode = await settings.GetAsync(SettingKeys.ModerationMode, "hybrid", ct);
        var flags = new List<string>();
        if (mode == "manual")
        {
            flags.Add(ReviewFlagCodes.Manual);
        }

        if (mode != "auto")
        {
            var rules = await settings.GetAsync(SettingKeys.ModerationRules, new ModerationRulesSetting(), ct);
            if (rules.BannedKeywords)
            {
                flags.AddRange(hits.Where(k => k.Severity == KeywordSeverity.Review).Select(k => ReviewFlagCodes.KeywordPrefix + k.Phrase));
            }

            if (rules.NewAccountFirstListings > 0 && input.IsNewListing
                && await db.Set<Listing>().CountAsync(l => l.SellerId == input.SellerId, ct) < rules.NewAccountFirstListings)
            {
                flags.Add(ReviewFlagCodes.NewAccount);
            }

            if (rules.ContactInDescription && HasContactInfo($"{input.Title}\n{input.Description}"))
            {
                flags.Add(ReviewFlagCodes.ContactInfo);
            }

            if (rules.AbnormalPrice && rules.AbnormalPriceFactor > 1
                && await GetMedianPriceAsync(input.CategoryId, ct) is { } median
                && (input.Price < median / rules.AbnormalPriceFactor || input.Price > median * rules.AbnormalPriceFactor))
            {
                flags.Add(ReviewFlagCodes.AbnormalPrice);
            }

            if (rules.ReportedAccount)
            {
                var since = clock.GetUtcNow() - ReportedWindow;
                if (await db.Set<ListingReport>().AnyAsync(r => r.SellerId == input.SellerId && r.CreatedAt > since && r.Status != ReportStatus.Dismissed, ct))
                {
                    flags.Add(ReviewFlagCodes.ReportedAccount);
                }
            }
        }

        return new ScreeningResult(blocked, flags.Distinct().ToList());
    }

    /// <summary>Thử một đoạn chữ với danh sách từ khoá (trang quản trị: "thử từ khoá").</summary>
    public async Task<IReadOnlyList<(string Phrase, string Severity)>> TestAsync(string text, CancellationToken ct)
    {
        var prepared = KeywordMatcher.Prepare(text);
        return (await GetKeywordsAsync(ct)).Where(k => KeywordMatcher.Matches(prepared, k.Normalized)).Select(k => (k.Phrase, k.Severity)).ToList();
    }

    public void InvalidateKeywords() => cache.Remove(KeywordsCacheKey);

    private async Task<IReadOnlyList<CachedKeyword>> GetKeywordsAsync(CancellationToken ct) =>
        await cache.GetOrCreateAsync(KeywordsCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            return (IReadOnlyList<CachedKeyword>)await db.Set<BannedKeyword>().AsNoTracking()
                .Select(k => new CachedKeyword(k.Phrase, k.Normalized, k.Severity))
                .ToListAsync(ct);
        }) ?? [];

    /// <summary>Trung vị giá tin đang hiển thị trong danh mục (cần ≥ 10 tin để có ý nghĩa). Nhớ 1 giờ.</summary>
    private async Task<decimal?> GetMedianPriceAsync(Guid categoryId, CancellationToken ct) =>
        await cache.GetOrCreateAsync($"moderation:median:{categoryId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            var row = await db.Database.SqlQuery<MedianRow>($"""
                SELECT count(*)::int AS sample_count, percentile_cont(0.5) WITHIN GROUP (ORDER BY price)::numeric AS median
                FROM listings.listings WHERE category_id = {categoryId} AND status = 'Active'
                """).FirstAsync(ct);
            return row.SampleCount >= MinPriceSamples ? row.Median : null;
        });

    private sealed record MedianRow(int SampleCount, decimal? Median);

    private sealed record CachedKeyword(string Phrase, string Normalized, string Severity);

    /// <summary>SĐT Việt Nam (kể cả viết cách "09 01.234 567", "+84...") hoặc link / tên miền trong tiêu đề, mô tả.</summary>
    internal static bool HasContactInfo(string text)
    {
        var compact = DigitSeparators().Replace(text, string.Empty);
        return Phone().IsMatch(compact) || Link().IsMatch(text.ToLowerInvariant());
    }

    // Bỏ khoảng trắng/dấu chấm/gạch NẰM GIỮA hai chữ số: "0901 234.567" → "0901234567".
    [GeneratedRegex(@"(?<=\d)[\s.\-_]+(?=\d)")]
    private static partial Regex DigitSeparators();

    [GeneratedRegex(@"(?<!\d)(?:\+?84|0)[35789]\d{8}(?!\d)")]
    private static partial Regex Phone();

    [GeneratedRegex(@"https?://|www\.|\b[a-z0-9-]{2,}\.(?:com|vn|net|org|me|io|shop|store|xyz|info|biz|co|ly|gl|link|site|online)\b")]
    private static partial Regex Link();
}

/// <summary>
/// Khớp từ khoá cấm không dấu + biến thể viết tách (mục 7.3):
/// "Hàng GIẢ", "hang gia", "h.à.n.g g.i.ả", "h a n g g i a", "hàng_giả", "hànggiả" đều khớp "hàng giả".
/// Khớp theo ranh giới từ (không khớp "hang gia" trong "chang giay") để tránh chặn nhầm.
/// </summary>
public static class KeywordMatcher
{
    /// <summary>Chuẩn hoá từ khoá admin nhập: "Hàng  Giả!" → "hang gia". Rỗng nếu không còn chữ/số.</summary>
    public static string NormalizeKeyword(string phrase) => string.Join(' ', Tokens(phrase));

    /// <summary>Chuẩn bị đoạn văn một lần, khớp nhiều từ khoá.</summary>
    public static PreparedText Prepare(string text)
    {
        var tokens = MergeSingleLetters(Tokens(text));
        return new PreparedText($" {string.Join(' ', tokens)} ", tokens.ToHashSet());
    }

    public static bool Matches(PreparedText text, string normalizedKeyword)
    {
        if (normalizedKeyword.Length == 0)
        {
            return false;
        }

        // "hang gia" trong " ... hang gia ... "; hoặc dạng viết liền "hanggia" là một từ của đoạn văn.
        return text.Spaced.Contains($" {normalizedKeyword} ", StringComparison.Ordinal)
            || text.Tokens.Contains(normalizedKeyword.Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    private static List<string> Tokens(string text)
    {
        var normalized = VietnameseText.Normalize(text);
        var tokens = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in normalized)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0)
            {
                tokens.Add(sb.ToString());
                sb.Clear();
            }
        }

        if (sb.Length > 0)
        {
            tokens.Add(sb.ToString());
        }

        return tokens;
    }

    /// <summary>Gộp chuỗi chữ cái đứng riêng lẻ: "h a n g g i a" → "hanggia" (kiểu né bộ lọc).</summary>
    private static List<string> MergeSingleLetters(List<string> tokens)
    {
        var result = new List<string>(tokens.Count);
        var run = new StringBuilder();
        foreach (var token in tokens)
        {
            if (token.Length == 1)
            {
                run.Append(token);
                continue;
            }

            Flush();
            result.Add(token);
        }

        Flush();
        return result;

        void Flush()
        {
            if (run.Length == 0)
            {
                return;
            }

            // 1 ký tự đứng riêng giữ nguyên (vd size "m"); từ 3 ký tự liền trở lên mới coi là viết tách.
            if (run.Length < 3)
            {
                result.AddRange(run.ToString().Select(c => c.ToString()));
            }
            else
            {
                result.Add(run.ToString());
            }

            run.Clear();
        }
    }
}

public sealed record PreparedText(string Spaced, HashSet<string> Tokens);

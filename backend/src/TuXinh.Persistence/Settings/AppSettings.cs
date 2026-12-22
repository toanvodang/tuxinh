using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Caching.Hybrid;

namespace TuXinh.Persistence.Settings;

/// <summary>Cấu hình hệ thống admin sửa được trong trang quản trị (giới hạn tin/ngày, push, hệ số HOT...).</summary>
public sealed class AppSetting
{
    public required string Key { get; init; }
    public required string Value { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

internal sealed class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> b)
    {
        b.ToTable("settings", "platform");
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(100);
        b.Property(x => x.Value).HasColumnType("jsonb");
    }
}

public interface IAppSettings
{
    Task<T> GetAsync<T>(string key, T fallback, CancellationToken ct = default);

    /// <summary>
    /// Ghi giá trị (JSON) vào DbContext — lưu cùng SaveChanges của thao tác gọi, rồi gọi <see cref="InvalidateAsync"/>.
    /// Trả giá trị cũ (JSON thô) để ghi nhật ký.
    /// </summary>
    Task<string?> SetAsync<T>(string key, T value, Guid? updatedBy, CancellationToken ct = default);

    /// <summary>Xoá cache cấu hình (sau khi SaveChanges).</summary>
    Task InvalidateAsync(CancellationToken ct = default);
}

internal sealed class AppSettings(AppDbContext db, HybridCache cache) : IAppSettings
{
    public const string CacheTag = "settings";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HybridCacheEntryOptions Options = new()
    {
        Expiration = TimeSpan.FromMinutes(2),
        LocalCacheExpiration = TimeSpan.FromSeconds(60),
    };

    public async Task<string?> SetAsync<T>(string key, T value, Guid? updatedBy, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, Json);
        var row = await db.Set<AppSetting>().FirstOrDefaultAsync(s => s.Key == key, ct);
        var old = row?.Value;
        if (row is null)
        {
            db.Add(new AppSetting { Key = key, Value = json, UpdatedAt = DateTimeOffset.UtcNow, UpdatedBy = updatedBy });
        }
        else
        {
            row.Value = json;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedBy = updatedBy;
        }

        return old;
    }

    public async Task InvalidateAsync(CancellationToken ct = default) => await cache.RemoveByTagAsync(CacheTag, ct);

    public async Task<T> GetAsync<T>(string key, T fallback, CancellationToken ct = default)
    {
        var all = await cache.GetOrCreateAsync(
            "platform:settings",
            async token => await db.Set<AppSetting>().AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, token),
            Options, [CacheTag], ct);

        if (!all.TryGetValue(key, out var raw))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(raw, Json) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }
}

public static class SettingKeys
{
    public const string MaxImages = "listing.max_images";
    public const string MaxImageMb = "listing.max_image_mb";
    public const string DailyLimit = "listing.daily_limit";
    public const string ExpireDays = "listing.expire_days";
    public const string BumpCooldownHours = "bump.cooldown_hours";
    public const string BumpDailyPerUser = "bump.daily_per_user";
    public const string ModerationMode = "moderation.mode";
    public const string ReportAutoHideThreshold = "reports.auto_hide_threshold";
    public const string HotWeights = "hot.weights";
    public const string HotMaxPerSeller = "hot.max_per_seller";

    /// <summary>
    /// Bắt buộc đăng nhập mới xem được SĐT/Zalo người bán. Giai đoạn 1: false (khách vãng lai xem được).
    /// Giai đoạn 2: admin bật true — không cần sửa code, trang chi tiết không phải dựng lại (SĐT không nằm trong HTML).
    /// </summary>
    public const string ContactRequireLogin = "contact.require_login";

    /// <summary>
    /// Phiên bản hiện hành của Điều khoản sử dụng / Quy chế hoạt động / đồng ý xử lý dữ liệu cá nhân (mục 6.7).
    /// Admin tăng phiên bản khi văn bản đổi → người dùng phải đồng ý lại ở lần đăng nhập kế tiếp trước khi đăng tin mới.
    /// </summary>
    public const string LegalTermsVersion = "legal.terms_version";
    public const string LegalRulesVersion = "legal.rules_version";
    public const string LegalPrivacyVersion = "legal.privacy_version";

    /// <summary>Mức xác thực tối thiểu để được đăng tin (mục 6.4): "none" | "email" | "phone". Mặc định "email".</summary>
    public const string MinVerificationToPost = "listing.min_verification";

    /// <summary>
    /// Ai được đăng tin: <see cref="PostingModes.Everyone"/> (sàn rao vặt) hoặc <see cref="PostingModes.Staff"/>
    /// (chỉ tài khoản quản trị — shop tự bán / nhận ký gửi rồi tự đăng). Mặc định "staff": chưa đăng ký sàn TMĐT.
    /// </summary>
    public const string PostingMode = "listing.posting_mode";

    /// <summary>Đóng dấu logo mờ góc ảnh tin (mục 4.2). Chỉ áp dụng cho ảnh tải lên sau khi bật.</summary>
    public const string Watermark = "listing.watermark";

    /// <summary>Phiên bản lời cam kết khi đăng tin (mục 4.5). Đổi nội dung cam kết → tăng phiên bản.</summary>
    public const string ListingCommitmentVersion = "listing.commitment_version";

    /// <summary>Quy tắc chuyển sang duyệt tay ở chế độ "hybrid" (mục 7.3), admin bật/tắt từng quy tắc.</summary>
    public const string ModerationRules = "moderation.rules";

    /// <summary>Lý do từ chối / gỡ tin mẫu (mục 7.3, 7.4): [{code, text}].</summary>
    public const string RejectReasons = "moderation.reject_reasons";

    /// <summary>Xác thực 2 lớp của tài khoản quản trị có hiệu lực bao nhiêu giờ trong một phiên đăng nhập.</summary>
    public const string AdminMfaHours = "admin.mfa_hours";

    /// <summary>
    /// Zalo của shop (SĐT 10 số hoặc link https://zalo.me/...): nút "Nhắn Zalo cho shop" trên trang ký gửi.
    /// Rỗng = không hiện nút. Xem <see cref="ShopZalo"/>.
    /// </summary>
    public const string ShopZalo = "shop.zalo";

    /// <summary>
    /// SĐT của shop (10 số). Chế độ chỉ shop: nút Gọi trên mọi tin dùng số này thay cho SĐT tài khoản đã đăng tin.
    /// Rỗng = dùng Zalo của shop nếu đó là SĐT; cả hai rỗng thì vẫn dùng liên hệ của tài khoản đăng tin.
    /// </summary>
    public const string ShopPhone = "shop.phone";

    /// <summary>Địa chỉ cửa hàng (một dòng, tối đa 200 ký tự): hiện ở chân trang kèm bản đồ Google. Rỗng = ẩn.</summary>
    public const string ShopAddress = "shop.address";

    /// <summary>Giờ mở cửa (chữ tự do, một dòng, tối đa 100 ký tự, vd "9:00 – 21:00, thứ 2 – chủ nhật"): chân trang. Rỗng = ẩn.</summary>
    public const string ShopHours = "shop.hours";

    /// <summary>
    /// Thông tin hộ kinh doanh / người bán công bố ở chân trang (NĐ 52/2013, sửa bởi NĐ 85/2021):
    /// {name, regNo, regIssued, taxCode}. Trường rỗng = ẩn; cả bốn rỗng = ẩn cả dòng.
    /// </summary>
    public const string ShopBusiness = "shop.business";

    /// <summary>Link trang Facebook của shop (https://facebook.com/...), phần Liên hệ ở chân trang. Rỗng = ẩn.</summary>
    public const string ShopFacebook = "shop.facebook";

    /// <summary>Link kênh TikTok của shop (https://www.tiktok.com/@...), phần Liên hệ ở chân trang. Rỗng = ẩn.</summary>
    public const string ShopTiktok = "shop.tiktok";
}

/// <summary>Chuẩn hoá link mạng xã hội của shop: chỉ nhận https:// đúng tên miền (chống chèn link lạ vào chân trang).</summary>
public static class SocialLink
{
    public static readonly string[] FacebookHosts = ["facebook.com", "fb.com", "fb.me"];
    public static readonly string[] TiktokHosts = ["tiktok.com"];

    /// <summary>Link đã chuẩn hoá; chuỗi rỗng = tắt; null = không hợp lệ. Thiếu "https://" thì tự thêm.</summary>
    public static string? Normalize(string? input, string[] hosts)
    {
        var value = input?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        if (value.Length > 200
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !hosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase))
            || uri.AbsolutePath.Length <= 1)
        {
            return null;
        }

        // Giữ query (facebook.com/profile.php?id=...), bỏ phần #...
        return string.IsNullOrEmpty(uri.Query) ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/') : uri.GetLeftPart(UriPartial.Query);
    }
}

/// <param name="Name">Tên hộ kinh doanh (vd "Hộ kinh doanh Tủ Xinh").</param>
/// <param name="RegNo">Số giấy chứng nhận đăng ký hộ kinh doanh.</param>
/// <param name="RegIssued">Ngày cấp và nơi cấp, chữ tự do (vd "12/01/2027, UBND phường X, TP.HCM").</param>
/// <param name="TaxCode">Mã số thuế: 10 số, hoặc 10 số + "-" + 3 số.</param>
public sealed record BusinessInfoSetting(string Name = "", string RegNo = "", string RegIssued = "", string TaxCode = "")
{
    public bool IsEmpty => Name.Length == 0 && RegNo.Length == 0 && RegIssued.Length == 0 && TaxCode.Length == 0;
}

/// <summary>Chuẩn hoá Zalo của shop: nhận SĐT Việt Nam 10 số (bỏ khoảng trắng, dấu chấm, gạch) hoặc link https://zalo.me/....</summary>
public static partial class ShopZalo
{
    /// <summary>Giá trị lưu vào cấu hình, hoặc null nếu không hợp lệ. Chuỗi rỗng là hợp lệ (tắt nút).</summary>
    public static string? Normalize(string? input)
    {
        var value = input?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (LinkRegex().IsMatch(value))
        {
            return value;
        }

        var digits = Separators().Replace(value, string.Empty);
        return PhoneRegex().IsMatch(digits) ? digits : null;
    }

    /// <summary>SĐT 10 số (bỏ khoảng trắng, dấu chấm, gạch); chuỗi rỗng = chưa nhập; null = không hợp lệ.</summary>
    public static string? NormalizePhone(string? input)
    {
        var digits = Separators().Replace(input?.Trim() ?? string.Empty, string.Empty);
        return digits.Length == 0 ? string.Empty : PhoneRegex().IsMatch(digits) ? digits : null;
    }

    /// <summary>
    /// Liên hệ của shop cho nút Gọi/Zalo trên trang tin: (SĐT, link Zalo). SĐT: shop.phone, trống thì lấy shop.zalo nếu đó là SĐT.
    /// Trả null khi chưa cấu hình gì.
    /// </summary>
    public static (string? Phone, string? ZaloUrl)? Contact(string? storedPhone, string? storedZalo)
    {
        var zalo = Normalize(storedZalo);
        var phone = NormalizePhone(storedPhone) is { Length: > 0 } p ? p
            : zalo is { Length: > 0 } z && !z.StartsWith("https://", StringComparison.Ordinal) ? z
            : null;
        var zaloUrl = ToUrl(storedZalo);
        return phone is null && zaloUrl is null ? null : (phone, zaloUrl);
    }

    /// <summary>Link mở Zalo cho trình duyệt, null nếu chưa cấu hình / không hợp lệ.</summary>
    public static string? ToUrl(string? stored) => Normalize(stored) switch
    {
        null or "" => null,
        var v when v.StartsWith("https://", StringComparison.Ordinal) => v,
        var v => $"https://zalo.me/{v}",
    };

    [System.Text.RegularExpressions.GeneratedRegex(@"^https://zalo\.me/[\w.-]{1,100}$")]
    private static partial System.Text.RegularExpressions.Regex LinkRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"^0\d{9}$")]
    private static partial System.Text.RegularExpressions.Regex PhoneRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"[\s.\-]")]
    private static partial System.Text.RegularExpressions.Regex Separators();
}

/// <param name="NewAccountFirstListings">N tin đầu tiên của tài khoản mới phải duyệt tay; 0 = tắt.</param>
/// <param name="AbnormalPriceFactor">Giá thấp hơn trung vị danh mục / hệ số, hoặc cao hơn trung vị × hệ số → duyệt tay.</param>
public sealed record ModerationRulesSetting(
    bool BannedKeywords = true,
    int NewAccountFirstListings = 3,
    bool ContactInDescription = true,
    bool AbnormalPrice = true,
    decimal AbnormalPriceFactor = 5,
    bool ReportedAccount = true);

public static class PostingModes
{
    public const string Everyone = "everyone";
    public const string Staff = "staff";

    public static readonly string[] All = [Everyone, Staff];
}

public sealed record ReasonTemplate(string Code, string Text);

public sealed record DailyLimitSetting(int Basic, int PhoneVerified);

public sealed record HotWeightsSetting(int View, int Favorite, int Contact);

/// <summary>Giá trị mặc định theo tài liệu yêu cầu; chỉ thêm key còn thiếu, không ghi đè giá trị admin đã sửa.</summary>
internal sealed class PlatformSeeder(TimeProvider clock) : IDataSeeder
{
    public int Order => 0;

    public async Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        var defaults = new Dictionary<string, string>
        {
            [SettingKeys.MaxImages] = "10",
            [SettingKeys.MaxImageMb] = "10",
            [SettingKeys.DailyLimit] = """{"basic":5,"phoneVerified":20}""",
            [SettingKeys.ExpireDays] = "30",
            [SettingKeys.BumpCooldownHours] = "24",
            [SettingKeys.BumpDailyPerUser] = "5",
            [SettingKeys.ModerationMode] = "\"hybrid\"",
            [SettingKeys.ReportAutoHideThreshold] = "3",
            [SettingKeys.HotWeights] = """{"view":1,"favorite":3,"contact":5}""",
            [SettingKeys.HotMaxPerSeller] = "2",
            [SettingKeys.ContactRequireLogin] = "false",
            [SettingKeys.LegalTermsVersion] = "\"1\"",
            [SettingKeys.LegalRulesVersion] = "\"1\"",
            [SettingKeys.LegalPrivacyVersion] = "\"1\"",
            [SettingKeys.MinVerificationToPost] = "\"email\"",
            [SettingKeys.Watermark] = "false",
            [SettingKeys.PostingMode] = "\"staff\"",
            [SettingKeys.ListingCommitmentVersion] = "\"1\"",
            [SettingKeys.ModerationRules] =
                """{"bannedKeywords":true,"newAccountFirstListings":3,"contactInDescription":true,"abnormalPrice":true,"abnormalPriceFactor":5,"reportedAccount":true}""",
            [SettingKeys.RejectReasons] = """
                [{"code":"fake","text":"Hàng giả, hàng nhái thương hiệu"},
                 {"code":"banned_item","text":"Hàng cấm đăng (đồ lót đã qua sử dụng, hàng không rõ nguồn gốc…)"},
                 {"code":"wrong_category","text":"Sai danh mục, vui lòng chọn lại danh mục phù hợp"},
                 {"code":"bad_images","text":"Ảnh không rõ, không phải ảnh thật của sản phẩm hoặc lấy từ nơi khác"},
                 {"code":"contact_in_text","text":"Không ghi số điện thoại, link ngoài trong tiêu đề/mô tả — người mua liên hệ qua nút Gọi/Zalo"},
                 {"code":"duplicate","text":"Tin trùng lặp — hãy dùng nút Làm mới cho tin cũ"},
                 {"code":"misleading","text":"Nội dung, giá không đúng thực tế hoặc gây hiểu nhầm"},
                 {"code":"offensive","text":"Nội dung phản cảm"},
                 {"code":"scam","text":"Dấu hiệu lừa đảo"}]
                """,
            [SettingKeys.AdminMfaHours] = "12",
            [SettingKeys.ShopZalo] = "\"\"",
            [SettingKeys.ShopPhone] = "\"\"",
            [SettingKeys.ShopAddress] = "\"\"",
            [SettingKeys.ShopHours] = "\"\"",
            [SettingKeys.ShopFacebook] = "\"\"",
            [SettingKeys.ShopTiktok] = "\"\"",
            [SettingKeys.ShopBusiness] = """{"name":"","regNo":"","regIssued":"","taxCode":""}""",
        };

        var existing = await db.Set<AppSetting>().Select(s => s.Key).ToListAsync(ct);
        foreach (var (key, value) in defaults.Where(d => !existing.Contains(d.Key)))
        {
            db.Add(new AppSetting { Key = key, Value = value, UpdatedAt = clock.GetUtcNow() });
        }

        await db.SaveChangesAsync(ct);
    }
}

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

    /// <summary>Đóng dấu logo mờ góc ảnh tin (mục 4.2). Chỉ áp dụng cho ảnh tải lên sau khi bật.</summary>
    public const string Watermark = "listing.watermark";

    /// <summary>Phiên bản lời cam kết khi đăng tin (mục 4.5). Đổi nội dung cam kết → tăng phiên bản.</summary>
    public const string ListingCommitmentVersion = "listing.commitment_version";
}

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
            [SettingKeys.ListingCommitmentVersion] = "\"1\"",
        };

        var existing = await db.Set<AppSetting>().Select(s => s.Key).ToListAsync(ct);
        foreach (var (key, value) in defaults.Where(d => !existing.Contains(d.Key)))
        {
            db.Add(new AppSetting { Key = key, Value = value, UpdatedAt = clock.GetUtcNow() });
        }

        await db.SaveChangesAsync(ct);
    }
}

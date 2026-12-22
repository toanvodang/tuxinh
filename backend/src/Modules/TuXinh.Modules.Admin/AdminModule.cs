using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Admin;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Modules;

namespace TuXinh.Modules.Admin;

/// <summary>
/// Phần quản trị dùng chung: nhật ký thao tác quản trị (mục 7.4) và cấu hình hệ thống (mục 7.2).
/// Màn hình quản trị của từng nghiệp vụ (duyệt tin, người dùng, danh mục, nội dung) nằm trong module của nghiệp vụ đó.
/// </summary>
public sealed class AdminModule : IModule
{
    public string Name => "Admin";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IModelContributor, AdminModelContributor>();
        services.AddHttpContextAccessor();
        services.AddScoped<IAdminAuditLog, AdminAuditLog>();
        services.AddScoped<AdminAuditQueries>();
        services.AddScoped<PlatformSettingsService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var admin = api.MapGroup("/admin").WithTags("Admin: system").AddEndpointFilter(async (ctx, next) =>
        {
            ctx.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(ctx);
        });

        admin.MapGet("/settings", async (PlatformSettingsService s, CancellationToken ct) => TypedResults.Ok(await s.GetAsync(ct)))
            .WithName("AdminGetSettings")
            .RequireAuthorization(AdminPolicies.Any);

        admin.MapPut("/settings", (PlatformSettingsDto body, HttpContext http, PlatformSettingsService s, CancellationToken ct) =>
                s.UpdateAsync(http.User.UserId()!.Value, body, ct))
            .WithName("AdminUpdateSettings")
            .RequireAuthorization(AdminPolicies.System);

        admin.MapGet("/audit", async (Guid? actor, string? action, string? targetType, string? targetId, long? before,
                    AdminAuditQueries q, CancellationToken ct) =>
                TypedResults.Ok(await q.GetAsync(actor, action, targetType, targetId, before, ct)))
            .WithName("AdminAuditLog")
            .WithSummary("Nhật ký thao tác quản trị, mới trước. Chỉ đọc. before: Id dòng cuối trang trước.")
            .RequireAuthorization(AdminPolicies.System);
    }
}

/// <summary>Toàn bộ cấu hình admin sửa được (mục 7.2 [Bổ sung]). Phiên bản văn bản pháp lý chỉ đọc: đổi bằng cách đăng phiên bản trang mới.</summary>
public sealed record PlatformSettingsDto(
    int MaxImages,
    int MaxImageMb,
    DailyLimitSetting DailyLimit,
    int ExpireDays,
    int BumpCooldownHours,
    int BumpDailyPerUser,
    string ModerationMode,
    ModerationRulesSetting ModerationRules,
    IReadOnlyList<ReasonTemplate> RejectReasons,
    int ReportAutoHideThreshold,
    HotWeightsSetting HotWeights,
    int HotMaxPerSeller,
    bool ContactRequireLogin,
    string MinVerificationToPost,
    bool Watermark,
    int AdminMfaHours,
    string? LegalTermsVersion = null,
    string? LegalRulesVersion = null,
    string? LegalPrivacyVersion = null,
    string? CommitmentVersion = null,
    string? PostingMode = null,
    string? ShopZalo = null,
    string? ShopPhone = null,
    string? ShopAddress = null,
    string? ShopHours = null,
    BusinessInfoSetting? ShopBusiness = null,
    string? ShopFacebook = null,
    string? ShopTiktok = null);

internal sealed class PlatformSettingsService(AppDbContext db, IAppSettings settings, IAdminAuditLog audit)
{
    private static readonly string[] Modes = ["auto", "manual", "hybrid"];
    private static readonly string[] Levels = ["none", "email", "phone"];

    public async Task<PlatformSettingsDto> GetAsync(CancellationToken ct) => new(
        await settings.GetAsync(SettingKeys.MaxImages, 10, ct),
        await settings.GetAsync(SettingKeys.MaxImageMb, 10, ct),
        await settings.GetAsync(SettingKeys.DailyLimit, new DailyLimitSetting(5, 20), ct),
        await settings.GetAsync(SettingKeys.ExpireDays, 30, ct),
        await settings.GetAsync(SettingKeys.BumpCooldownHours, 24, ct),
        await settings.GetAsync(SettingKeys.BumpDailyPerUser, 5, ct),
        await settings.GetAsync(SettingKeys.ModerationMode, "hybrid", ct),
        await settings.GetAsync(SettingKeys.ModerationRules, new ModerationRulesSetting(), ct),
        await settings.GetAsync<List<ReasonTemplate>>(SettingKeys.RejectReasons, [], ct),
        await settings.GetAsync(SettingKeys.ReportAutoHideThreshold, 3, ct),
        await settings.GetAsync(SettingKeys.HotWeights, new HotWeightsSetting(1, 3, 5), ct),
        await settings.GetAsync(SettingKeys.HotMaxPerSeller, 2, ct),
        await settings.GetAsync(SettingKeys.ContactRequireLogin, false, ct),
        await settings.GetAsync(SettingKeys.MinVerificationToPost, "email", ct),
        await settings.GetAsync(SettingKeys.Watermark, false, ct),
        await settings.GetAsync(SettingKeys.AdminMfaHours, 12, ct),
        await settings.GetAsync(SettingKeys.LegalTermsVersion, "1", ct),
        await settings.GetAsync(SettingKeys.LegalRulesVersion, "1", ct),
        await settings.GetAsync(SettingKeys.LegalPrivacyVersion, "1", ct),
        await settings.GetAsync(SettingKeys.ListingCommitmentVersion, "1", ct),
        await settings.GetAsync(SettingKeys.PostingMode, PostingModes.Staff, ct),
        await settings.GetAsync(SettingKeys.ShopZalo, string.Empty, ct),
        await settings.GetAsync(SettingKeys.ShopPhone, string.Empty, ct),
        await settings.GetAsync(SettingKeys.ShopAddress, string.Empty, ct),
        await settings.GetAsync(SettingKeys.ShopHours, string.Empty, ct),
        await settings.GetAsync(SettingKeys.ShopBusiness, new BusinessInfoSetting(), ct),
        await settings.GetAsync(SettingKeys.ShopFacebook, string.Empty, ct),
        await settings.GetAsync(SettingKeys.ShopTiktok, string.Empty, ct));

    public async Task<IResult> UpdateAsync(Guid actorId, PlatformSettingsDto body, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        void Range(string field, int value, int min, int max, string label)
        {
            if (value < min || value > max)
            {
                errors[field] = [$"{label}: từ {min} đến {max}."];
            }
        }

        Range("maxImages", body.MaxImages, 1, 20, "Số ảnh tối đa mỗi tin");
        Range("maxImageMb", body.MaxImageMb, 1, 20, "Dung lượng ảnh tối đa (MB)");
        Range("dailyLimit.basic", body.DailyLimit?.Basic ?? -1, 0, 500, "Tin/ngày (tài khoản cơ bản)");
        Range("dailyLimit.phoneVerified", body.DailyLimit?.PhoneVerified ?? -1, 0, 500, "Tin/ngày (đã xác thực SĐT)");
        Range("expireDays", body.ExpireDays, 7, 180, "Thời hạn tin (ngày)");
        Range("bumpCooldownHours", body.BumpCooldownHours, 1, 168, "Khoảng cách giữa 2 lần làm mới (giờ)");
        Range("bumpDailyPerUser", body.BumpDailyPerUser, 0, 100, "Lượt làm mới mỗi ngày");
        Range("reportAutoHideThreshold", body.ReportAutoHideThreshold, 0, 50, "Ngưỡng báo cáo tự ẩn (0 = tắt)");
        Range("hotMaxPerSeller", body.HotMaxPerSeller, 1, 10, "Số tin HOT tối đa mỗi người bán");
        Range("adminMfaHours", body.AdminMfaHours, 1, 168, "Hiệu lực mã 2FA trong phiên (giờ)");
        Range("moderationRules.newAccountFirstListings", body.ModerationRules?.NewAccountFirstListings ?? -1, 0, 20, "Số tin đầu của tài khoản mới phải duyệt");
        if (body.HotWeights is null || new[] { body.HotWeights.View, body.HotWeights.Favorite, body.HotWeights.Contact }.Any(w => w is < 0 or > 100))
        {
            errors["hotWeights"] = ["Hệ số HOT: từ 0 đến 100."];
        }

        if (!Modes.Contains(body.ModerationMode))
        {
            errors["moderationMode"] = ["Chế độ duyệt không hợp lệ."];
        }

        if (!Levels.Contains(body.MinVerificationToPost))
        {
            errors["minVerificationToPost"] = ["Mức xác thực không hợp lệ."];
        }

        if (body.PostingMode is not null && !PostingModes.All.Contains(body.PostingMode))
        {
            errors["postingMode"] = ["Chế độ đăng tin không hợp lệ."];
        }

        // null = client cũ không gửi trường này → giữ nguyên giá trị đang lưu.
        var shopZalo = body.ShopZalo is null ? null : Persistence.Settings.ShopZalo.Normalize(body.ShopZalo);
        if (body.ShopZalo is not null && shopZalo is null)
        {
            errors["shopZalo"] = ["Zalo của shop: số điện thoại 10 số (vd 0901234567) hoặc link https://zalo.me/..."];
        }

        var shopPhone = body.ShopPhone is null ? null : Persistence.Settings.ShopZalo.NormalizePhone(body.ShopPhone);
        if (body.ShopPhone is not null && shopPhone is null)
        {
            errors["shopPhone"] = ["Số điện thoại shop: 10 số, vd 0901234567."];
        }

        // Địa chỉ một dòng: gộp xuống dòng / khoảng trắng thừa thành một dấu cách.
        var shopAddress = body.ShopAddress is null ? null : string.Join(' ', body.ShopAddress.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (shopAddress is { Length: > 200 })
        {
            errors["shopAddress"] = ["Địa chỉ shop: tối đa 200 ký tự."];
        }

        var shopHours = body.ShopHours is null ? null : string.Join(' ', body.ShopHours.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (shopHours is { Length: > 100 })
        {
            errors["shopHours"] = ["Giờ mở cửa: tối đa 100 ký tự."];
        }

        static string OneLine(string? v) => string.Join(' ', (v ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var shopBusiness = body.ShopBusiness is null ? null : new BusinessInfoSetting(
            OneLine(body.ShopBusiness.Name),
            OneLine(body.ShopBusiness.RegNo),
            OneLine(body.ShopBusiness.RegIssued),
            OneLine(body.ShopBusiness.TaxCode).Replace(" ", string.Empty, StringComparison.Ordinal));
        if (shopBusiness is not null)
        {
            if (shopBusiness.Name.Length > 150)
            {
                errors["shopBusiness.name"] = ["Tên hộ kinh doanh: tối đa 150 ký tự."];
            }

            if (shopBusiness.RegNo.Length > 50)
            {
                errors["shopBusiness.regNo"] = ["Số giấy chứng nhận: tối đa 50 ký tự."];
            }

            if (shopBusiness.RegIssued.Length > 150)
            {
                errors["shopBusiness.regIssued"] = ["Ngày cấp, nơi cấp: tối đa 150 ký tự."];
            }

            if (shopBusiness.TaxCode.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(shopBusiness.TaxCode, @"^\d{10}(-\d{3})?$"))
            {
                errors["shopBusiness.taxCode"] = ["Mã số thuế: 10 số, hoặc 10 số-3 số (vd 0312345678-001)."];
            }
        }

        var shopFacebook = body.ShopFacebook is null ? null : SocialLink.Normalize(body.ShopFacebook, SocialLink.FacebookHosts);
        if (body.ShopFacebook is not null && shopFacebook is null)
        {
            errors["shopFacebook"] = ["Facebook: dán link trang của shop, vd https://facebook.com/tuxinh."];
        }

        var shopTiktok = body.ShopTiktok is null ? null : SocialLink.Normalize(body.ShopTiktok, SocialLink.TiktokHosts);
        if (body.ShopTiktok is not null && shopTiktok is null)
        {
            errors["shopTiktok"] = ["TikTok: dán link kênh của shop, vd https://www.tiktok.com/@tuxinh."];
        }

        if (body.ModerationRules is { AbnormalPriceFactor: < 2 or > 100 })
        {
            errors["moderationRules.abnormalPriceFactor"] = ["Hệ số giá bất thường: từ 2 đến 100."];
        }

        var reasons = (body.RejectReasons ?? [])
            .Select(r => new ReasonTemplate(r.Code?.Trim() ?? string.Empty, r.Text?.Trim() ?? string.Empty))
            .ToList();
        if (reasons.Count is 0 or > 30 || reasons.Any(r => r.Code.Length is 0 or > 30 || r.Text.Length is < 5 or > 200)
            || reasons.Select(r => r.Code).Distinct().Count() != reasons.Count)
        {
            errors["rejectReasons"] = ["Lý do mẫu: 1–30 dòng, mã 1–30 ký tự không trùng, nội dung 5–200 ký tự."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var changes = new List<(string Key, object Value)>
        {
            (SettingKeys.MaxImages, body.MaxImages),
            (SettingKeys.MaxImageMb, body.MaxImageMb),
            (SettingKeys.DailyLimit, body.DailyLimit!),
            (SettingKeys.ExpireDays, body.ExpireDays),
            (SettingKeys.BumpCooldownHours, body.BumpCooldownHours),
            (SettingKeys.BumpDailyPerUser, body.BumpDailyPerUser),
            (SettingKeys.ModerationMode, body.ModerationMode),
            (SettingKeys.ModerationRules, body.ModerationRules!),
            (SettingKeys.RejectReasons, reasons),
            (SettingKeys.ReportAutoHideThreshold, body.ReportAutoHideThreshold),
            (SettingKeys.HotWeights, body.HotWeights!),
            (SettingKeys.HotMaxPerSeller, body.HotMaxPerSeller),
            (SettingKeys.ContactRequireLogin, body.ContactRequireLogin),
            (SettingKeys.MinVerificationToPost, body.MinVerificationToPost),
            (SettingKeys.Watermark, body.Watermark),
            (SettingKeys.AdminMfaHours, body.AdminMfaHours),
        };
        if (body.PostingMode is not null)
        {
            changes.Add((SettingKeys.PostingMode, body.PostingMode));
        }

        if (shopZalo is not null)
        {
            changes.Add((SettingKeys.ShopZalo, shopZalo));
        }

        if (shopPhone is not null)
        {
            changes.Add((SettingKeys.ShopPhone, shopPhone));
        }

        if (shopAddress is not null)
        {
            changes.Add((SettingKeys.ShopAddress, shopAddress));
        }

        if (shopHours is not null)
        {
            changes.Add((SettingKeys.ShopHours, shopHours));
        }

        if (shopFacebook is not null)
        {
            changes.Add((SettingKeys.ShopFacebook, shopFacebook));
        }

        if (shopTiktok is not null)
        {
            changes.Add((SettingKeys.ShopTiktok, shopTiktok));
        }

        if (shopBusiness is not null)
        {
            changes.Add((SettingKeys.ShopBusiness, shopBusiness));
        }

        var changed = 0;
        foreach (var (key, value) in changes)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            var old = await settings.SetAsync(key, value, actorId, ct);
            if (old is null || !JsonEquals(old, json))
            {
                audit.Record("setting.update", "setting", key, old is null ? null : System.Text.Json.JsonDocument.Parse(old).RootElement, value);
                changed++;
            }
        }

        await db.SaveChangesAsync(ct);
        await settings.InvalidateAsync(ct);
        return TypedResults.Ok(new { changed, settings = await GetAsync(ct) });
    }

    /// <summary>So nội dung JSON không phụ thuộc khoảng trắng (jsonb của PostgreSQL tự định dạng lại).</summary>
    private static bool JsonEquals(string a, string b)
    {
        using var x = System.Text.Json.JsonDocument.Parse(a);
        using var y = System.Text.Json.JsonDocument.Parse(b);
        return System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(x.RootElement.GetRawText()),
            System.Text.Json.Nodes.JsonNode.Parse(y.RootElement.GetRawText()));
    }
}

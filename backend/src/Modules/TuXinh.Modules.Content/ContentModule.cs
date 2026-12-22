using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Admin;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Http;
using TuXinh.SharedKernel.Modules;
using TuXinh.SharedKernel.Storage;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Content;

public sealed record PageDto(string Slug, string Title, int Version, string Body, DateTimeOffset PublishedAt, string? LegalDocument, string? ChangeNote);

public sealed record PageVersionSummary(int Version, string Title, DateTimeOffset PublishedAt, string? ChangeNote, string? ConsentVersion);

public sealed record BannerDto(Guid Id, string Title, string ImageUrl, string ImageUrlSmall, int Width, int Height, string? LinkUrl);

public sealed record MenuItemDto(string Label, string Url);

/// <param name="PostingOpen">Người dùng thường được đăng tin (listing.posting_mode = "everyone"); false = chỉ shop đăng → ẩn nút "Đăng tin".</param>
/// <param name="ShopZaloUrl">Link Zalo của shop (cấu hình shop.zalo), null = chưa cấu hình → web không hiện nút "Nhắn Zalo".</param>
/// <param name="ShopPhone">SĐT shop cho phần Liên hệ ở chân trang (shop.phone, trống thì shop.zalo nếu là SĐT); null = ẩn.</param>
/// <param name="ShopAddress">Địa chỉ shop (shop.address) cho phần Liên hệ + bản đồ; null = ẩn.</param>
/// <param name="ShopHours">Giờ mở cửa (shop.hours) cho phần Liên hệ; null = ẩn.</param>
/// <param name="ShopFacebook">Link Facebook của shop (shop.facebook); null = ẩn.</param>
/// <param name="ShopTiktok">Link TikTok của shop (shop.tiktok); null = ẩn.</param>
/// <param name="ShopBusiness">Thông tin hộ kinh doanh (shop.business) ở chân trang; null = chưa điền gì → ẩn.</param>
public sealed record SiteContentDto(
    IReadOnlyList<MenuItemDto> HeaderMenu,
    IReadOnlyList<MenuItemDto> FooterMenu,
    IReadOnlyList<BannerDto> HomeBanners,
    bool PostingOpen,
    string? ShopZaloUrl,
    string? ShopPhone = null,
    string? ShopAddress = null,
    string? ShopHours = null,
    BusinessInfoSetting? ShopBusiness = null,
    string? ShopFacebook = null,
    string? ShopTiktok = null);

public sealed record AdminPageRow(Guid Id, string Slug, string Title, string? LegalDocument, int CurrentVersion, DateTimeOffset UpdatedAt);

public sealed record AdminPageVersionDto(int Version, string Title, string Body, string? ChangeNote, string? ConsentVersion, DateTimeOffset PublishedAt, Guid PublishedBy);

public sealed record AdminPageDetail(AdminPageRow Page, IReadOnlyList<AdminPageVersionDto> Versions);

public sealed record CreatePageRequest(string Slug, string Title);

/// <param name="RequireReconsent">Văn bản pháp lý: người dùng phải đồng ý lại ở lần đăng nhập kế tiếp. Sửa lỗi chính tả thì để false.</param>
public sealed record PublishPageRequest(string Title, string Body, string? ChangeNote, bool RequireReconsent);

public sealed record AdminBannerDto(
    Guid Id, string Title, string ImageKey, string ImageUrl, int Width, int Height, string? LinkUrl, string Placement,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, int SortOrder, bool IsActive, string State);

public sealed record SaveBannerRequest(string Title, string ImageKey, int Width, int Height, string? LinkUrl, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, int SortOrder, bool IsActive);

public sealed record BannerImageDto(string Key, string Url, int Width, int Height);

public sealed record AdminMenuItemDto(string Location, string Label, string Url, int SortOrder, bool IsActive);

public sealed record SaveMenuRequest(IReadOnlyList<AdminMenuItemDto> Items);

/// <summary>Nội dung do biên tập quản lý (mục 7.1, 7.2): trang tĩnh có phiên bản, banner hẹn giờ, menu.</summary>
public sealed class ContentModule : IModule
{
    public string Name => "Content";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IModelContributor, ContentModelContributor>();
        services.AddScoped<ContentService>();
        services.AddScoped<IDataSeeder, ContentSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var pub = api.MapGroup("/content").WithTags("Content");

        pub.MapGet("/site", async (ContentService s, CancellationToken ct) => TypedResults.Ok(await s.GetSiteAsync(ct)))
            .WithName("GetSiteContent")
            .WithSummary("Menu + banner đang trong khung giờ hiển thị.")
            .WithPublicCache(60);

        pub.MapGet("/pages/{slug}", async Task<IResult> (string slug, ContentService s, CancellationToken ct) =>
                await s.GetPageAsync(slug, null, ct) is { } page ? TypedResults.Ok(page) : TypedResults.NotFound())
            .WithName("GetPage")
            .WithPublicCache(300);

        pub.MapGet("/pages/{slug}/versions", async (string slug, ContentService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetVersionsAsync(slug, ct)))
            .WithName("GetPageVersions")
            .WithPublicCache(300);

        pub.MapGet("/pages/{slug}/versions/{version:int}", async Task<IResult> (string slug, int version, ContentService s, CancellationToken ct) =>
                await s.GetPageAsync(slug, version, ct) is { } page ? TypedResults.Ok(page) : TypedResults.NotFound())
            .WithName("GetPageVersion")
            .WithPublicCache(3600);

        var admin = api.MapGroup("/admin/content").WithTags("Admin: content").RequireAuthorization(AdminPolicies.Content)
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(ctx);
            });

        admin.MapGet("/pages", async (ContentService s, CancellationToken ct) => TypedResults.Ok(await s.AdminPagesAsync(ct)))
            .WithName("AdminGetPages");
        admin.MapPost("/pages", (CreatePageRequest body, HttpContext http, ContentService s, CancellationToken ct) =>
                s.CreatePageAsync(Id(http), body, ct))
            .WithName("AdminCreatePage");
        admin.MapGet("/pages/{id:guid}", async Task<IResult> (Guid id, ContentService s, CancellationToken ct) =>
                await s.AdminPageAsync(id, ct) is { } page ? TypedResults.Ok(page) : TypedResults.NotFound())
            .WithName("AdminGetPage");
        admin.MapPost("/pages/{id:guid}/versions", (Guid id, PublishPageRequest body, HttpContext http, ContentService s,
                    IAuthorizationService authz, CancellationToken ct) =>
                s.PublishAsync(Id(http), id, body, async () => (await authz.AuthorizeAsync(http.User, AdminPolicies.System)).Succeeded, ct))
            .WithName("AdminPublishPage")
            .WithSummary("Đăng phiên bản mới. Văn bản pháp lý chỉ quản trị viên đăng được (có thể bắt người dùng đồng ý lại).");

        admin.MapGet("/banners", async (ContentService s, CancellationToken ct) => TypedResults.Ok(await s.AdminBannersAsync(ct)))
            .WithName("AdminGetBanners");
        admin.MapPost("/banners/image", (IFormFile? file, ContentService s, CancellationToken ct) => s.UploadBannerImageAsync(file, ct))
            .WithName("AdminUploadBannerImage")
            .DisableAntiforgery() // chống CSRF bằng header X-Requested-With (middleware chung)
            .WithMetadata(new RequestSizeLimitAttribute(12 * 1024 * 1024));
        admin.MapPost("/banners", (SaveBannerRequest body, ContentService s, CancellationToken ct) => s.SaveBannerAsync(null, body, ct))
            .WithName("AdminCreateBanner");
        admin.MapPut("/banners/{id:guid}", (Guid id, SaveBannerRequest body, ContentService s, CancellationToken ct) => s.SaveBannerAsync(id, body, ct))
            .WithName("AdminUpdateBanner");
        admin.MapDelete("/banners/{id:guid}", (Guid id, ContentService s, CancellationToken ct) => s.DeleteBannerAsync(id, ct))
            .WithName("AdminDeleteBanner");

        admin.MapGet("/menu", async (ContentService s, CancellationToken ct) => TypedResults.Ok(await s.AdminMenuAsync(ct)))
            .WithName("AdminGetMenu");
        admin.MapPut("/menu", (SaveMenuRequest body, ContentService s, CancellationToken ct) => s.SaveMenuAsync(body, ct))
            .WithName("AdminSaveMenu");
    }

    private static Guid Id(HttpContext http) => http.User.UserId()!.Value;
}

internal sealed partial class ContentService(
    AppDbContext db,
    IAppSettings settings,
    IAdminAuditLog audit,
    IFileStorage storage,
    IImageProcessor images,
    TimeProvider clock)
{
    public static readonly IReadOnlyDictionary<string, string> LegalSettingKeys = new Dictionary<string, string>
    {
        ["terms"] = SettingKeys.LegalTermsVersion,
        ["rules"] = SettingKeys.LegalRulesVersion,
        ["privacy"] = SettingKeys.LegalPrivacyVersion,
    };

    // ---------------------------------------------------------------- Công khai

    public async Task<SiteContentDto> GetSiteAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var menu = await db.Set<MenuItem>().AsNoTracking().Where(m => m.IsActive).OrderBy(m => m.SortOrder).ToListAsync(ct);
        var banners = await db.Set<Banner>().AsNoTracking()
            .Where(b => b.IsActive && b.Placement == "home_top" && (b.StartsAt == null || b.StartsAt <= now) && (b.EndsAt == null || b.EndsAt > now))
            .OrderBy(b => b.SortOrder)
            .Take(5)
            .ToListAsync(ct);
        return new SiteContentDto(
            menu.Where(m => m.Location == "header").Select(m => new MenuItemDto(m.Label, m.Url)).ToList(),
            menu.Where(m => m.Location == "footer").Select(m => new MenuItemDto(m.Label, m.Url)).ToList(),
            banners.Select(ToDto).ToList(),
            await settings.GetAsync(SettingKeys.PostingMode, PostingModes.Staff, ct) == PostingModes.Everyone,
            ShopZalo.ToUrl(await settings.GetAsync(SettingKeys.ShopZalo, string.Empty, ct)),
            ShopZalo.Contact(await settings.GetAsync(SettingKeys.ShopPhone, string.Empty, ct), await settings.GetAsync(SettingKeys.ShopZalo, string.Empty, ct))?.Phone,
            await settings.GetAsync(SettingKeys.ShopAddress, string.Empty, ct) is { Length: > 0 } address ? address : null,
            await settings.GetAsync(SettingKeys.ShopHours, string.Empty, ct) is { Length: > 0 } hours ? hours : null,
            await settings.GetAsync(SettingKeys.ShopBusiness, new BusinessInfoSetting(), ct) is { IsEmpty: false } business ? business : null,
            SocialLink.Normalize(await settings.GetAsync(SettingKeys.ShopFacebook, string.Empty, ct), SocialLink.FacebookHosts) is { Length: > 0 } fb ? fb : null,
            SocialLink.Normalize(await settings.GetAsync(SettingKeys.ShopTiktok, string.Empty, ct), SocialLink.TiktokHosts) is { Length: > 0 } tt ? tt : null);
    }

    public async Task<PageDto?> GetPageAsync(string slug, int? version, CancellationToken ct)
    {
        var page = await db.Set<Page>().AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug && p.CurrentVersion > 0, ct);
        if (page is null)
        {
            return null;
        }

        var v = version ?? page.CurrentVersion;
        var row = await db.Set<PageVersion>().AsNoTracking().FirstOrDefaultAsync(x => x.PageId == page.Id && x.Version == v, ct);
        return row is null ? null : new PageDto(page.Slug, row.Title, row.Version, row.Body, row.PublishedAt, page.LegalDocument, row.ChangeNote);
    }

    public async Task<IReadOnlyList<PageVersionSummary>> GetVersionsAsync(string slug, CancellationToken ct) =>
        await db.Set<PageVersion>().AsNoTracking()
            .Where(v => db.Set<Page>().Any(p => p.Id == v.PageId && p.Slug == slug))
            .OrderByDescending(v => v.Version)
            .Select(v => new PageVersionSummary(v.Version, v.Title, v.PublishedAt, v.ChangeNote, v.ConsentVersion))
            .ToListAsync(ct);

    // ---------------------------------------------------------------- Trang tĩnh (quản trị)

    public async Task<IReadOnlyList<AdminPageRow>> AdminPagesAsync(CancellationToken ct) =>
        await db.Set<Page>().AsNoTracking().OrderBy(p => p.LegalDocument == null).ThenBy(p => p.Slug)
            .Select(p => new AdminPageRow(p.Id, p.Slug, p.Title, p.LegalDocument, p.CurrentVersion, p.UpdatedAt))
            .ToListAsync(ct);

    public async Task<AdminPageDetail?> AdminPageAsync(Guid id, CancellationToken ct)
    {
        var p = await db.Set<Page>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null)
        {
            return null;
        }

        var versions = await db.Set<PageVersion>().AsNoTracking().Where(v => v.PageId == id).OrderByDescending(v => v.Version)
            .Select(v => new AdminPageVersionDto(v.Version, v.Title, v.Body, v.ChangeNote, v.ConsentVersion, v.PublishedAt, v.PublishedBy))
            .ToListAsync(ct);
        return new AdminPageDetail(new AdminPageRow(p.Id, p.Slug, p.Title, p.LegalDocument, p.CurrentVersion, p.UpdatedAt), versions);
    }

    public async Task<IResult> CreatePageAsync(Guid actorId, CreatePageRequest body, CancellationToken ct)
    {
        var slug = VietnameseText.Slugify(body.Slug, 60);
        var title = body.Title?.Trim() ?? string.Empty;
        if (slug.Length < 3)
        {
            return Invalid("slug", "Đường dẫn tối thiểu 3 ký tự (a-z, 0-9, gạch ngang).");
        }

        if (ReservedSlugs.Contains(slug))
        {
            return Invalid("slug", "Đường dẫn trùng với trang có sẵn của hệ thống.");
        }

        if (title.Length is < 2 or > 150)
        {
            return Invalid("title", "Tiêu đề từ 2 đến 150 ký tự.");
        }

        if (await db.Set<Page>().AnyAsync(p => p.Slug == slug, ct))
        {
            return Invalid("slug", "Đã có trang dùng đường dẫn này.");
        }

        var page = new Page(slug, title, null, clock.GetUtcNow());
        db.Add(page);
        audit.Record("page.create", "page", slug, null, new { slug, title });
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new { page.Id, page.Slug });
    }

    /// <summary>
    /// Đăng phiên bản mới (không sửa phiên bản cũ — giữ lịch sử). Văn bản pháp lý + bắt đồng ý lại → cập nhật phiên bản
    /// trong cấu hình legal.*_version: người dùng phải đồng ý lại trước khi đăng tin mới (mục 6.7).
    /// </summary>
    public async Task<IResult> PublishAsync(Guid actorId, Guid id, PublishPageRequest body, Func<Task<bool>> isSystemAdmin, CancellationToken ct)
    {
        var page = await db.Set<Page>().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (page is null)
        {
            return TypedResults.NotFound();
        }

        if (page.LegalDocument is not null && !await isSystemAdmin())
        {
            return TypedResults.Problem(title: "Chỉ quản trị viên được đăng phiên bản văn bản pháp lý.", statusCode: StatusCodes.Status403Forbidden,
                extensions: new Dictionary<string, object?> { ["code"] = "admin_forbidden" });
        }

        var title = body.Title?.Trim() ?? string.Empty;
        var text = (body.Body ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (title.Length is < 2 or > 150)
        {
            return Invalid("title", "Tiêu đề từ 2 đến 150 ký tự.");
        }

        if (text.Length is < 10 or > 100_000)
        {
            return Invalid("body", "Nội dung từ 10 đến 100.000 ký tự.");
        }

        var note = string.IsNullOrWhiteSpace(body.ChangeNote) ? null : body.ChangeNote.Trim() is var n && n.Length > 500 ? n[..500] : body.ChangeNote.Trim();
        if (page.LegalDocument is not null && body.RequireReconsent && note is null)
        {
            return Invalid("changeNote", "Ghi tóm tắt thay đổi — người dùng sẽ được yêu cầu đồng ý lại.");
        }

        var now = clock.GetUtcNow();
        var version = page.CurrentVersion + 1;
        string? consentVersion = null;
        if (page.LegalDocument is { } doc)
        {
            var key = LegalSettingKeys[doc];
            var current = await settings.GetAsync(key, "1", ct);
            consentVersion = body.RequireReconsent ? version.ToString(System.Globalization.CultureInfo.InvariantCulture) : current;
            if (consentVersion != current)
            {
                await settings.SetAsync(key, consentVersion, actorId, ct);
                audit.Record("setting.update", "setting", key, current, consentVersion, $"Đăng phiên bản {version} của {page.Slug}");
            }
        }

        db.Add(new PageVersion(page.Id, version, title, text, note, consentVersion, actorId, now));
        page.Publish(version, title, now);
        audit.Record("page.publish", "page", page.Slug, new { version = version - 1 }, new { version, title, consentVersion }, note);
        await db.SaveChangesAsync(ct);
        await settings.InvalidateAsync(ct);
        return TypedResults.Ok(new { version, consentVersion });
    }

    // ---------------------------------------------------------------- Banner

    public async Task<IReadOnlyList<AdminBannerDto>> AdminBannersAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return (await db.Set<Banner>().AsNoTracking().OrderBy(b => b.Placement).ThenBy(b => b.SortOrder).ToListAsync(ct))
            .Select(b => new AdminBannerDto(b.Id, b.Title, b.ImageKey, Url(b.ImageKey, "md"), b.Width, b.Height, b.LinkUrl, b.Placement,
                b.StartsAt, b.EndsAt, b.SortOrder, b.IsActive,
                !b.IsActive ? "off" : b.StartsAt > now ? "scheduled" : b.EndsAt <= now ? "ended" : "live"))
            .ToList();
    }

    public async Task<IResult> UploadBannerImageAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0 || file.Length > 10 * 1024 * 1024)
        {
            return Invalid("file", "Chọn ảnh tối đa 10 MB.");
        }

        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        ProcessedImage processed;
        try
        {
            processed = await images.ProcessListingImageAsync(bytes, watermark: false, ct);
        }
        catch (InvalidImageException ex)
        {
            return Invalid("file", ex.Message);
        }

        var now = clock.GetUtcNow();
        var key = $"b/{now:yyyy}/{now:MM}/{Guid.CreateVersion7():N}";
        foreach (var (suffix, data) in processed.Variants)
        {
            await storage.PutAsync($"{key}_{suffix}.webp", data, "image/webp", ct);
        }

        return TypedResults.Ok(new BannerImageDto(key, Url(key, "md"), processed.Width, processed.Height));
    }

    public async Task<IResult> SaveBannerAsync(Guid? id, SaveBannerRequest body, CancellationToken ct)
    {
        var title = body.Title?.Trim() ?? string.Empty;
        if (title.Length is < 2 or > 150)
        {
            return Invalid("title", "Tiêu đề từ 2 đến 150 ký tự (dùng làm chữ thay thế ảnh).");
        }

        if (!BannerKey().IsMatch(body.ImageKey ?? string.Empty))
        {
            return Invalid("imageKey", "Tải ảnh banner trước.");
        }

        var link = string.IsNullOrWhiteSpace(body.LinkUrl) ? null : body.LinkUrl.Trim();
        if (link is not null && !IsSafeLink(link))
        {
            return Invalid("linkUrl", "Link phải là đường dẫn nội bộ (bắt đầu bằng /) hoặc https://.");
        }

        if (body.StartsAt is { } s && body.EndsAt is { } e && e <= s)
        {
            return Invalid("endsAt", "Thời điểm kết thúc phải sau thời điểm bắt đầu.");
        }

        var now = clock.GetUtcNow();
        var banner = id is null ? null : await db.Set<Banner>().FirstOrDefaultAsync(b => b.Id == id, ct);
        if (id is not null && banner is null)
        {
            return TypedResults.NotFound();
        }

        var before = banner is null ? null : new { banner.Title, banner.ImageKey, banner.LinkUrl, banner.StartsAt, banner.EndsAt, banner.SortOrder, banner.IsActive };
        if (banner is null)
        {
            banner = new Banner { CreatedAt = now };
            db.Add(banner);
        }

        banner.Title = title;
        banner.ImageKey = body.ImageKey!;
        banner.Width = body.Width;
        banner.Height = body.Height;
        banner.LinkUrl = link;
        banner.StartsAt = body.StartsAt?.ToUniversalTime();
        banner.EndsAt = body.EndsAt?.ToUniversalTime();
        banner.SortOrder = body.SortOrder;
        banner.IsActive = body.IsActive;
        banner.UpdatedAt = now;
        audit.Record(id is null ? "banner.create" : "banner.update", "banner", banner.Id.ToString(), before,
            new { title, body.ImageKey, link, banner.StartsAt, banner.EndsAt, body.SortOrder, body.IsActive });
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new { banner.Id });
    }

    public async Task<IResult> DeleteBannerAsync(Guid id, CancellationToken ct)
    {
        var banner = await db.Set<Banner>().FirstOrDefaultAsync(b => b.Id == id, ct);
        if (banner is null)
        {
            return TypedResults.NotFound();
        }

        db.Remove(banner);
        audit.Record("banner.delete", "banner", id.ToString(), new { banner.Title, banner.ImageKey }, null);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    // ---------------------------------------------------------------- Menu

    public async Task<IReadOnlyList<AdminMenuItemDto>> AdminMenuAsync(CancellationToken ct) =>
        await db.Set<MenuItem>().AsNoTracking().OrderBy(m => m.Location).ThenBy(m => m.SortOrder)
            .Select(m => new AdminMenuItemDto(m.Location, m.Label, m.Url, m.SortOrder, m.IsActive))
            .ToListAsync(ct);

    /// <summary>Lưu cả menu một lần (thay thế toàn bộ): giao diện kéo thả sắp xếp rồi bấm Lưu.</summary>
    public async Task<IResult> SaveMenuAsync(SaveMenuRequest body, CancellationToken ct)
    {
        var items = body.Items ?? [];
        if (items.Count > 40)
        {
            return Invalid("items", "Tối đa 40 mục menu.");
        }

        foreach (var item in items)
        {
            if (item.Location is not ("header" or "footer") || item.Label?.Trim() is not { Length: >= 1 and <= 60 } || !IsSafeLink(item.Url?.Trim() ?? string.Empty))
            {
                return Invalid("items", $"Mục “{item.Label}”: tên 1–60 ký tự, link nội bộ (/...) hoặc https://.");
            }
        }

        var before = await AdminMenuAsync(ct);
        await db.Set<MenuItem>().ExecuteDeleteAsync(ct);
        db.AddRange(items.Select(i => new MenuItem { Location = i.Location, Label = i.Label.Trim(), Url = i.Url.Trim(), SortOrder = i.SortOrder, IsActive = i.IsActive }));
        audit.Record("menu.update", "menu", null, before, items);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private BannerDto ToDto(Banner b) => new(b.Id, b.Title, Url(b.ImageKey, "lg"), Url(b.ImageKey, "md"), b.Width, b.Height, b.LinkUrl);

    private string Url(string key, string size) => storage.GetPublicUrl($"{key}_{size}.webp");

    /// <summary>Đường dẫn nội bộ "/..." (không phải "//host") hoặc https://. Chặn javascript:, data:, http:.</summary>
    internal static bool IsSafeLink(string url) =>
        url.Length is > 0 and <= 500 && !url.Any(char.IsControl) && !url.Any(char.IsWhiteSpace)
        && ((url[0] == '/' && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal))
            || (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps));

    private static readonly HashSet<string> ReservedSlugs =
    [
        "c", "tin", "tim-kiem", "shop", "dang-nhap", "dang-ky", "dang-tin", "tai-khoan", "tin-cua-toi", "quan-tri", "api",
        "quen-mat-khau", "dat-lai-mat-khau", "xac-thuc-email", "yeu-thich", "thong-bao", "sitemap", "robots",
    ];

    private static IResult Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    [GeneratedRegex(@"^b/\d{4}/\d{2}/[0-9a-f]{32}$")]
    private static partial Regex BannerKey();
}

/// <summary>
/// Trang mặc định (nội dung tạm — luật sư soạn bản chính thức rồi biên tập đăng phiên bản mới) và menu chân trang.
/// Chỉ thêm khi chưa có: không ghi đè nội dung admin đã sửa.
/// </summary>
internal sealed class ContentSeeder(IAppSettings settings, TimeProvider clock) : IDataSeeder
{
    public int Order => 10;

    public async Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        (string Slug, string Title, string? Legal, string Body)[] pages =
        [
            ("dieu-khoan", "Điều khoản sử dụng", "terms", Placeholder("Điều khoản sử dụng")),
            ("quy-che", "Quy chế hoạt động", "rules", Placeholder("Quy chế hoạt động")),
            ("chinh-sach-bao-mat", "Chính sách bảo mật", "privacy", Placeholder("Chính sách bảo mật")),
            ("ho-tro", "Hỗ trợ", null, """
                # Hỗ trợ

                ## Mua hàng an toàn
                - Tủ Xinh không tham gia giao dịch giữa người mua và người bán.
                - Kiểm tra hàng trước khi trả tiền, không chuyển cọc cho người lạ.
                - Ưu tiên gặp ở nơi công cộng hoặc nhận hàng COD.

                ## Báo cáo vi phạm
                Bấm "Báo cáo" trên trang tin hoặc trang người bán. Chúng tôi xử lý và gửi kết quả qua email.
                """),
        ];

        var existing = await db.Set<Page>().Select(p => p.Slug).ToListAsync(ct);
        foreach (var p in pages.Where(p => !existing.Contains(p.Slug)))
        {
            var page = new Page(p.Slug, p.Title, p.Legal, now);
            var consent = p.Legal is null ? null : await settings.GetAsync(ContentService.LegalSettingKeys[p.Legal], "1", ct);
            db.Add(page);
            db.Add(new PageVersion(page.Id, 1, p.Title, p.Body.Trim(), "Bản tạm khi ra mắt", consent, Guid.Empty, now));
            page.Publish(1, p.Title, now);
        }

        if (!await db.Set<MenuItem>().AnyAsync(ct))
        {
            string[][] footer = [["Điều khoản sử dụng", "/dieu-khoan"], ["Quy chế hoạt động", "/quy-che"], ["Chính sách bảo mật", "/chinh-sach-bao-mat"], ["Hỗ trợ", "/ho-tro"]];
            for (var i = 0; i < footer.Length; i++)
            {
                db.Add(new MenuItem { Location = "footer", Label = footer[i][0], Url = footer[i][1], SortOrder = i });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static string Placeholder(string title) => $"""
        # {title}

        Văn bản chính thức đang được luật sư soạn thảo. Bản này chỉ để thử hệ thống quản lý phiên bản.

        ## Phiên bản
        - Mỗi lần cập nhật, văn bản được đăng thành phiên bản mới; các phiên bản cũ vẫn xem được.
        - Khi thay đổi quan trọng, bạn sẽ được yêu cầu đồng ý lại ở lần đăng nhập kế tiếp.
        """;
}

using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TuXinh.Modules.Listings.Application;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Listings.Infrastructure;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.Persistence.Jobs;
using TuXinh.Persistence.Outbox;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Http;
using TuXinh.SharedKernel.Modules;

namespace TuXinh.Modules.Listings;

public sealed class ListingsModule : IModule
{
    public string Name => "Listings";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IModelContributor, ListingsModelContributor>();
        services.AddScoped<IListingSearch, PostgresListingSearch>();
        services.AddScoped<IPromotedListingsProvider, NoPromotedListings>();
        services.AddScoped<ListingCardFactory>();
        services.AddScoped<ListingQueryParser>();
        services.AddScoped<ListingQueries>();
        services.AddScoped<ExpireListingsJob>();
        services.AddScoped<SellerListingsService>();
        services.AddScoped<ContentScreening>();
        services.AddScoped<ReportService>();
        services.AddScoped<AdminListingsService>();
        services.AddScoped<IDomainEventHandler<UserLocked>, AccountEventHandlers>();
        services.AddScoped<IDomainEventHandler<UserUnlocked>, AccountEventHandlers>();
        services.AddScoped<CleanupOrphanUploadsJob>();
        services.AddScoped<FavoritesService>();
        services.AddScoped<IDomainEventHandler<ListingPublished>, EngagementEventHandlers>();
        services.AddScoped<IDomainEventHandler<ListingSold>, EngagementEventHandlers>();
        services.AddScoped<IDomainEventHandler<ListingPriceDropped>, EngagementEventHandlers>();
        services.AddScoped<ExpiryReminderJob>();
        services.AddScoped<SearchTermRecorder>();
        services.AddScoped<SiteVisitRecorder>();
        services.AddScoped<StatsService>();
        services.AddScoped<ListingSearchRunner>();
        services.AddScoped<SearchSuggestService>();
        services.AddScoped<SavedSearchService>();
        services.AddScoped<SavedSearchAlertJob>();
        services.Configure<TurnstileOptions>(configuration.GetSection(TurnstileOptions.Section));
        services.AddHttpClient("turnstile", c => c.Timeout = TimeSpan.FromSeconds(5));
        services.AddScoped<ICaptchaVerifier, TurnstileVerifier>();
        services.AddSingleton<IRecurringJobsRegistration, ListingsJobs>();
        services.AddScoped<IDataSeeder, ListingsDemoSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGet("/home", async (ListingQueries queries, CancellationToken ct) =>
                TypedResults.Ok(await queries.GetHomeAsync(ct)))
            .WithTags("Listings")
            .WithName("GetHome")
            .WithPublicCache(30); // Trang chủ cache 30–60 giây (mục 5.1).

        var listings = api.MapGroup("/listings").WithTags("Listings");

        listings.MapGet("/", async Task<IResult> (HttpRequest request, ListingQueryParser parser, ListingSearchRunner runner, CancellationToken ct) =>
            {
                var (query, errors, _) = await parser.ParseAsync(request.Query, ct);
                if (query is null)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                return TypedResults.Ok(await runner.SearchAsync(query, ct));
            })
            .WithName("SearchListings")
            .WithSummary("Danh sách tin có lọc, sắp xếp, phân trang keyset. Từ khoá không ra tin → tự tìm gần đúng (fuzzy: true, 1 trang).")
            .WithPublicCache(30);

        listings.MapGet("/count", async Task<IResult> (HttpRequest request, ListingQueryParser parser, ListingSearchRunner runner, CancellationToken ct) =>
            {
                var (query, errors, _) = await parser.ParseAsync(request.Query, ct);
                if (query is null)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                return TypedResults.Ok(await runner.CountAsync(query, ct));
            })
            .WithName("CountListings")
            .WithSummary("Số tin khớp bộ lọc (tối đa 1000) để hiện \"Xem N tin\" trước khi áp dụng. Cùng tham số với GET /listings.")
            .WithPublicCache(30);

        api.MapGet("/search/suggest", async (string? q, SearchSuggestService s, CancellationToken ct) =>
                TypedResults.Ok(await s.SuggestAsync(q, ct)))
            .WithTags("Listings")
            .WithName("SuggestSearch")
            .WithSummary("Gợi ý khi gõ: danh mục khớp tên + từ khoá hay được tìm (có ra tin).")
            .WithPublicCache(300);

        listings.MapGet("/{seq:long}", async Task<IResult> (long seq, ListingQueries queries, CancellationToken ct) =>
                await queries.GetDetailAsync(seq, ct) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound())
            .WithName("GetListing")
            .WithPublicCache(60);

        listings.MapPost("/{seq:long}/views", async (long seq, HttpContext http, ListingQueries queries, CancellationToken ct) =>
            {
                await queries.RecordViewAsync(seq, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(), ct);
                return TypedResults.NoContent();
            })
            .WithName("RecordListingView")
            .RequireRateLimiting(RateLimitPolicies.Events);

        // SĐT người bán KHÔNG nằm trong GET /listings/{seq} (dữ liệu đó được cache công khai + ISR) mà lấy riêng ở đây:
        // không cache, giới hạn tần suất (30/phút theo tài khoản hoặc IP), ghi log — chống bot cào số. POST để proxy/CDN không bao giờ cache.
        listings.MapPost("/{seq:long}/contact", async Task<IResult> (
                long seq, HttpContext http, ListingQueries queries, IAppSettings settings, IUserRelations relations, ILogger<ListingsModule> logger, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";

                // Giai đoạn 2 bắt buộc đăng nhập: admin bật contact.require_login = true (mục 5.3) → khách nhận 401,
                // trang chi tiết chuyển sang trang đăng nhập rồi quay lại.
                var userId = http.User.UserId()?.ToString();
                if (await settings.GetAsync(SettingKeys.ContactRequireLogin, false, ct) && userId is null)
                {
                    return TypedResults.Problem(
                        title: "Vui lòng đăng nhập để xem số điện thoại người bán.",
                        statusCode: StatusCodes.Status401Unauthorized,
                        extensions: new Dictionary<string, object?> { ["code"] = "login_required" });
                }

                // Chặn (mục 6.6): một trong hai đã chặn người kia → không lấy được SĐT/Zalo qua nền tảng.
                if (http.User.UserId() is { } viewer && await queries.SellerOfActiveAsync(seq, ct) is { } seller
                    && await relations.IsBlockedEitherWayAsync(viewer, seller, ct))
                {
                    return TypedResults.Problem(
                        title: "Bạn không liên hệ được với người bán này.",
                        statusCode: StatusCodes.Status403Forbidden,
                        extensions: new Dictionary<string, object?> { ["code"] = "blocked" });
                }

                var ip = http.Connection.RemoteIpAddress?.ToString();
                var visitor = userId is not null ? $"u:{userId}" : $"{ip}|{http.Request.Headers.UserAgent}";
                if (await queries.RevealContactAsync(seq, visitor, ct) is not { } contact)
                {
                    return TypedResults.NotFound();
                }

                logger.LogInformation("Contact revealed for listing {Seq} by {UserId} from {Ip}", seq, userId ?? "anonymous", ip);
                return TypedResults.Ok(contact);
            })
            .WithName("RevealListingContact")
            .WithSummary("Lấy SĐT/Zalo người bán. Bắt đăng nhập hay không theo cấu hình contact.require_login.")
            .RequireRateLimiting(RateLimitPolicies.Contact);

        // Từ khoá tìm kiếm cho dashboard (mục 7.5, 8): trình duyệt báo sau khi hiện trang kết quả (trang đó được cache).
        api.MapPost("/events/search", async (SearchEventRequest body, HttpContext http, SearchTermRecorder recorder, CancellationToken ct) =>
            {
                var visitor = http.User.UserId() is { } uid ? $"u:{uid}" : $"{http.Connection.RemoteIpAddress}|{http.Request.Headers.UserAgent}";
                await recorder.RecordAsync(body, visitor, ct);
                return TypedResults.NoContent();
            })
            .WithTags("Listings")
            .WithName("RecordSearch")
            .WithSummary("Đếm 1 lượt tìm kiếm (từ khoá, có ra tin không). Không lưu người tìm.")
            .RequireRateLimiting(RateLimitPolicies.Events);

        // Lượt truy cập theo giờ (dashboard thống kê): trình duyệt báo khi bắt đầu 1 lượt truy cập.
        api.MapPost("/events/visit", async (VisitEventRequest body, HttpContext http, SiteVisitRecorder recorder, CancellationToken ct) =>
            {
                if (!SiteVisitRecorder.IsBot(http.Request.Headers.UserAgent))
                {
                    await recorder.RecordAsync(body, ct);
                }

                return TypedResults.NoContent();
            })
            .WithTags("Listings")
            .WithName("RecordVisit")
            .WithSummary("Đếm 1 lượt truy cập web (gom theo giờ). Không lưu người truy cập.")
            .RequireRateLimiting(RateLimitPolicies.Events);

        // Tin đã lưu (mục 6.5).
        var favorite = listings.MapGroup("/{seq:long}/favorite").RequireAuthorization().RequireRateLimiting(RateLimitPolicies.UserWrite);
        favorite.MapPut("/", (long seq, HttpContext http, FavoritesService s, CancellationToken ct) => s.AddAsync(http.User.UserId()!.Value, seq, ct))
            .WithName("FavoriteListing");
        favorite.MapDelete("/", (long seq, HttpContext http, FavoritesService s, CancellationToken ct) => s.RemoveAsync(http.User.UserId()!.Value, seq, ct))
            .WithName("UnfavoriteListing");

        var myFavorites = api.MapGroup("/me/favorites").WithTags("Listings").RequireAuthorization()
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(ctx);
            });
        myFavorites.MapGet("/", async (string? cursor, HttpContext http, FavoritesService s, CancellationToken ct) =>
                TypedResults.Ok(await s.PageAsync(http.User.UserId()!.Value, cursor, ct)))
            .WithName("GetMyFavorites");
        myFavorites.MapGet("/seqs", async (HttpContext http, FavoritesService s, CancellationToken ct) =>
                TypedResults.Ok(await s.SeqsAsync(http.User.UserId()!.Value, ct)))
            .WithName("GetMyFavoriteSeqs")
            .WithSummary("Seq các tin đã lưu (để tô trái tim trên thẻ tin).");

        // Tìm kiếm đã lưu (mục 3.5).
        var saved = api.MapGroup("/me/saved-searches").WithTags("Saved searches").RequireAuthorization()
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(ctx);
            });
        saved.MapGet("/", async (HttpContext http, SavedSearchService s, CancellationToken ct) =>
                TypedResults.Ok(await s.ListAsync(http.User.UserId()!.Value, ct)))
            .WithName("GetSavedSearches");
        saved.MapPost("/", (SaveSearchRequest body, HttpContext http, SavedSearchService s, CancellationToken ct) =>
                s.CreateAsync(http.User.UserId()!.Value, body, ct))
            .WithName("SaveSearch")
            .WithSummary("Lưu bộ lọc hiện tại. Đã lưu bộ lọc này rồi thì trả bản cũ.")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);
        saved.MapPatch("/{id:long}", (long id, UpdateSavedSearchRequest body, HttpContext http, SavedSearchService s, CancellationToken ct) =>
                s.UpdateAsync(http.User.UserId()!.Value, id, body, ct))
            .WithName("UpdateSavedSearch")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);
        saved.MapDelete("/{id:long}", (long id, HttpContext http, SavedSearchService s, CancellationToken ct) =>
                s.DeleteAsync(http.User.UserId()!.Value, id, ct))
            .WithName("DeleteSavedSearch")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        MapSellers(api);
        SellerEndpoints.Map(api);
        ReportEndpoints.Map(api);
        AdminListingsEndpoints.Map(api);

    }

    private static void MapSellers(IEndpointRouteBuilder api) =>
        api.MapGet("/sellers/{username}", async Task<IResult> (string username, ListingQueries queries, CancellationToken ct) =>
                username.Length <= 40 && await queries.GetSellerAsync(username.ToLowerInvariant(), ct) is { } seller
                    ? TypedResults.Ok(seller)
                    : TypedResults.NotFound())
            .WithTags("Sellers")
            .WithName("GetSeller")
            .WithSummary("Trang người bán: thông tin công khai. Danh sách tin: GET /listings?seller={username}.")
            .WithPublicCache(60);

    private sealed class ListingsJobs : IRecurringJobsRegistration
    {
        public void Register(IRecurringJobManager jobs)
        {
            jobs.AddOrUpdate<ExpireListingsJob>("listings-expire", j => j.RunAsync(CancellationToken.None), "*/15 * * * *");
            jobs.AddOrUpdate<CleanupOrphanUploadsJob>("listings-orphan-uploads", j => j.RunAsync(CancellationToken.None), Cron.Hourly);
            jobs.AddOrUpdate<ExpiryReminderJob>("listings-expiry-reminder", j => j.RunAsync(CancellationToken.None), "20 * * * *");
            jobs.AddOrUpdate<SavedSearchAlertJob>("listings-saved-search-alerts", j => j.RunAsync(CancellationToken.None), "40 * * * *");
        }
    }
}

/// <summary>Tin quá hạn (mặc định 30 ngày) tự chuyển "Hết hạn" (mục 4.4). Nhắc trước 3 ngày: <see cref="ExpiryReminderJob"/>.</summary>
internal sealed class ExpireListingsJob(AppDbContext db, TimeProvider clock)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Set<Listing>()
            .Where(l => l.Status == ListingStatus.Active && l.ExpiresAt < now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Status, ListingStatus.Expired)
                .SetProperty(l => l.UpdatedAt, now), ct);
    }
}

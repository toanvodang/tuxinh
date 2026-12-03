using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TuXinh.Modules.Listings.Application;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Http;

namespace TuXinh.Modules.Listings;

/// <summary>Báo cáo vi phạm từ người dùng (mục 4.7) — phải đăng nhập.</summary>
internal static class ReportEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/report-reasons", () => TypedResults.Ok(ReportService.Reasons()))
            .WithTags("Reports")
            .WithName("GetReportReasons")
            .WithPublicCache(3600);

        api.MapPost("/listings/{seq:long}/reports", (long seq, ReportRequest body, HttpContext http, ReportService s, CancellationToken ct) =>
                s.ReportListingAsync(http.User.UserId()!.Value, seq, body, http.Connection.RemoteIpAddress?.ToString(), ct))
            .WithTags("Reports")
            .WithName("ReportListing")
            .RequireAuthorization()
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        api.MapPost("/sellers/{username}/reports", (string username, ReportRequest body, HttpContext http, ReportService s, CancellationToken ct) =>
                username.Length > 40
                    ? Task.FromResult<IResult>(TypedResults.NotFound())
                    : s.ReportSellerAsync(http.User.UserId()!.Value, username, body, http.Connection.RemoteIpAddress?.ToString(), ct))
            .WithTags("Reports")
            .WithName("ReportSeller")
            .RequireAuthorization()
            .RequireRateLimiting(RateLimitPolicies.UserWrite);
    }
}

/// <summary>/api/v1/admin/...: duyệt tin, tin đăng, báo cáo, từ khoá cấm (kiểm duyệt), ghim tin (biên tập).</summary>
internal static class AdminListingsEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var admin = api.MapGroup("/admin").AddEndpointFilter(NoStore);
        var moderation = admin.MapGroup("").WithTags("Admin: moderation").RequireAuthorization(AdminPolicies.Moderation);

        moderation.MapGet("/moderation/summary", async (AdminListingsService s, CancellationToken ct) => TypedResults.Ok(await s.GetSummaryAsync(ct)))
            .WithName("AdminModerationSummary");

        moderation.MapGet("/stats", (string? unit, DateOnly? from, DateOnly? to, StatsService s, CancellationToken ct) => s.GetAsync(unit, from, to, ct))
            .WithName("AdminStats")
            .WithSummary("Dashboard thống kê (mục 7.5). unit: day | week | month; from/to: yyyy-MM-dd theo giờ VN, tự làm tròn về đầu kỳ.");

        moderation.MapGet("/moderation/reasons", async (AdminListingsService s, CancellationToken ct) => TypedResults.Ok(await s.GetReasonsAsync(ct)))
            .WithName("AdminReasonTemplates");

        moderation.MapGet("/moderation/queue", async (string? flag, AdminListingsService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetQueueAsync(flag, ct)))
            .WithName("AdminModerationQueue")
            .WithSummary("Tin chờ duyệt, cũ trước. flag: manual | keyword | new_account | contact_info | abnormal_price | reported_account.");

        moderation.MapPost("/moderation/decisions", (DecisionRequest body, AdminListingsService s, CancellationToken ct) => s.DecideAsync(body, ct))
            .WithName("AdminModerationDecide")
            .WithSummary("Duyệt / từ chối hàng loạt (tối đa 100 tin).");

        moderation.MapGet("/listings", async (string? q, string? status, string? seller, int? page, AdminListingsService s, CancellationToken ct) =>
                TypedResults.Ok(await s.SearchAsync(q, status, seller, page ?? 1, ct)))
            .WithName("AdminSearchListings")
            .WithSummary("q: số tin hoặc từ khoá tiêu đề; seller: Id, tên đăng nhập, email hoặc SĐT người bán.");

        moderation.MapGet("/listings/{seq:long}", async Task<IResult> (long seq, AdminListingsService s, CancellationToken ct) =>
                await s.GetDetailAsync(seq, ct) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound())
            .WithName("AdminGetListing");

        moderation.MapPost("/listings/{seq:long}/remove", (long seq, RemoveListingRequest body, HttpContext http, AdminListingsService s, CancellationToken ct) =>
                s.RemoveAsync(Id(http), seq, body, ct))
            .WithName("AdminRemoveListing");

        moderation.MapPost("/listings/{seq:long}/restore", (long seq, HttpContext http, AdminListingsService s, CancellationToken ct) =>
                s.RestoreAsync(Id(http), seq, ct))
            .WithName("AdminRestoreListing");

        moderation.MapGet("/reports", async (string? status, AdminListingsService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetReportGroupsAsync(status, ct)))
            .WithName("AdminReportGroups")
            .WithSummary("Báo cáo gộp theo tin / người bán. status: open (mặc định) | resolved (30 ngày gần nhất).");

        moderation.MapGet("/reports/items", async (long? listingSeq, Guid? sellerId, AdminListingsService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetReportsAsync(listingSeq, sellerId, ct)))
            .WithName("AdminReportItems");

        moderation.MapPost("/reports/resolve", (ResolveReportsRequest body, HttpContext http, AdminListingsService s, CancellationToken ct) =>
                s.ResolveReportsAsync(Id(http), body, ct))
            .WithName("AdminResolveReports");

        moderation.MapGet("/keywords", async (AdminListingsService s, CancellationToken ct) => TypedResults.Ok(await s.GetKeywordsAsync(ct)))
            .WithName("AdminGetKeywords");

        moderation.MapPost("/keywords", (AddKeywordRequest body, HttpContext http, AdminListingsService s, CancellationToken ct) =>
                s.AddKeywordAsync(Id(http), body, ct))
            .WithName("AdminAddKeyword");

        moderation.MapPut("/keywords/{id:guid}", (Guid id, UpdateKeywordRequest body, AdminListingsService s, CancellationToken ct) =>
                s.UpdateKeywordAsync(id, body, ct))
            .WithName("AdminUpdateKeyword");

        moderation.MapDelete("/keywords/{id:guid}", (Guid id, AdminListingsService s, CancellationToken ct) => s.DeleteKeywordAsync(id, ct))
            .WithName("AdminDeleteKeyword");

        moderation.MapPost("/keywords/test", async (TestKeywordsRequest body, AdminListingsService s, CancellationToken ct) =>
                TypedResults.Ok(await s.TestKeywordsAsync(body, ct)))
            .WithName("AdminTestKeywords");

        var content = admin.MapGroup("/home-pins").WithTags("Admin: content").RequireAuthorization(AdminPolicies.Content);

        content.MapGet("/", async (AdminListingsService s, CancellationToken ct) => TypedResults.Ok(await s.GetPinsAsync(ct)))
            .WithName("AdminGetHomePins");

        content.MapPut("/", (PinRequest body, HttpContext http, AdminListingsService s, CancellationToken ct) => s.PinAsync(Id(http), body, ct))
            .WithName("AdminPinListing");

        content.MapDelete("/{seq:long}", (long seq, AdminListingsService s, CancellationToken ct) => s.UnpinAsync(seq, ct))
            .WithName("AdminUnpinListing");
    }

    private static Guid Id(HttpContext http) => http.User.UserId()!.Value;

    private static async ValueTask<object?> NoStore(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        ctx.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(ctx);
    }
}

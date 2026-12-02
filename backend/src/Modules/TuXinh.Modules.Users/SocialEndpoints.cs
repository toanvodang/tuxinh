using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TuXinh.Modules.Users.Application;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Http;

namespace TuXinh.Modules.Users;

/// <summary>Theo dõi / chặn người dùng (mục 6.5, 6.6), chuông thông báo, hủy nhận email.</summary>
internal static class SocialEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var noStore = (EndpointFilterDelegate next) => (EndpointFilterDelegate)(async ctx =>
        {
            ctx.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(ctx);
        });

        // Quan hệ với một người bán: trang shop/trang tin dùng chung cache nên trình duyệt hỏi riêng phần này.
        var sellers = api.MapGroup("/sellers/{username}").WithTags("Social").RequireAuthorization().AddEndpointFilterFactory((_, next) => noStore(next));
        sellers.MapGet("/relation", (string username, HttpContext http, SocialService s, CancellationToken ct) => s.RelationAsync(Id(http), username, ct))
            .WithName("GetSellerRelation");
        sellers.MapPut("/follow", (string username, HttpContext http, SocialService s, CancellationToken ct) => s.FollowAsync(Id(http), username, ct))
            .WithName("FollowSeller")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);
        sellers.MapDelete("/follow", (string username, HttpContext http, SocialService s, CancellationToken ct) => s.UnfollowAsync(Id(http), username, ct))
            .WithName("UnfollowSeller")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);
        sellers.MapPut("/block", (string username, HttpContext http, SocialService s, CancellationToken ct) => s.BlockAsync(Id(http), username, ct))
            .WithName("BlockUser")
            .WithSummary("Chặn: không thấy tin của người này, hai bên không lấy được SĐT/Zalo của nhau qua nền tảng.")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);
        sellers.MapDelete("/block", (string username, HttpContext http, SocialService s, CancellationToken ct) => s.UnblockAsync(Id(http), username, ct))
            .WithName("UnblockUser")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        var me = api.MapGroup("/me").WithTags("Social").RequireAuthorization().AddEndpointFilterFactory((_, next) => noStore(next));
        me.MapGet("/following", async (HttpContext http, SocialService s, CancellationToken ct) => TypedResults.Ok(await s.FollowingAsync(Id(http), ct)))
            .WithName("GetFollowing");
        me.MapGet("/blocks", async (HttpContext http, SocialService s, CancellationToken ct) => TypedResults.Ok(await s.BlocksAsync(Id(http), ct)))
            .WithName("GetBlocks");

        me.MapGet("/notifications", async (long? before, HttpContext http, SocialService s, CancellationToken ct) =>
                TypedResults.Ok(await s.NotificationsAsync(Id(http), before, ct)))
            .WithName("GetNotifications");
        me.MapGet("/notifications/unread-count", async (HttpContext http, SocialService s, CancellationToken ct) =>
                TypedResults.Ok(new { unread = await s.UnreadAsync(Id(http), ct) }))
            .WithName("GetUnreadNotificationCount");
        me.MapPost("/notifications/read", async (MarkReadRequest body, HttpContext http, SocialService s, CancellationToken ct) =>
                TypedResults.Ok(new { unread = await s.MarkReadAsync(Id(http), body, ct) }))
            .WithName("MarkNotificationsRead");

        // Hủy nhận email: không cần đăng nhập (mã ký trong link chứng minh quyền).
        var unsub = api.MapGroup("/notifications/unsubscribe").WithTags("Social").AddEndpointFilterFactory((_, next) => noStore(next));
        unsub.MapGet("/", IResult (string? t, SocialService s) => s.Describe(t) is { } info ? TypedResults.Ok(info) : TypedResults.NotFound())
            .WithName("DescribeUnsubscribe")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);
        unsub.MapPost("/", (UnsubscribeRequest body, SocialService s, CancellationToken ct) => s.UnsubscribeAsync(body.Token, ct))
            .WithName("Unsubscribe")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);
        // Nút "Hủy đăng ký" của Gmail/Yahoo (RFC 8058): POST form "List-Unsubscribe=One-Click", mã nằm trên URL.
        unsub.MapPost("/one-click", (string? t, SocialService s, CancellationToken ct) => s.UnsubscribeAsync(t, ct))
            .WithName("UnsubscribeOneClick")
            .DisableAntiforgery()
            .ExcludeFromDescription()
            .RequireRateLimiting(RateLimitPolicies.Sensitive);
    }

    private static Guid Id(HttpContext http) => http.User.UserId()!.Value;
}

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using TuXinh.Modules.Listings.Application;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Http;

namespace TuXinh.Modules.Listings;

/// <summary>/api/v1/my/...: tin của người đang đăng nhập (đăng, sửa, nháp, làm mới, quản lý). Không bao giờ cache.</summary>
internal static class SellerEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        // Tải ảnh: 1 ảnh/request (mạng 4G chập chờn thì chỉ tải lại ảnh lỗi). Nới giới hạn body riêng endpoint này.
        api.MapPost("/uploads/listing-images", (IFormFile? file, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.UploadAsync(Id(http), file, ct))
            .WithTags("My listings")
            .WithName("UploadListingImage")
            .RequireAuthorization()
            .DisableAntiforgery() // chống CSRF bằng header X-Requested-With (middleware chung)
            .WithMetadata(new RequestSizeLimitAttribute(12 * 1024 * 1024))
            .RequireRateLimiting(RateLimitPolicies.UserWrite)
            .AddEndpointFilter(NoStore);

        var my = api.MapGroup("/my").WithTags("My listings").RequireAuthorization().AddEndpointFilter(NoStore);

        my.MapGet("/listings", async (string? status, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetMineAsync(Id(http), status, ct)))
            .WithName("GetMyListings");

        my.MapPost("/listings", (SubmitListingRequest body, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.CreateAsync(Id(http), body, http, ct))
            .WithName("CreateListing")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        my.MapGet("/listings/{seq:long}", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.GetEditableAsync(Id(http), seq, ct))
            .WithName("GetMyListing");

        my.MapPut("/listings/{seq:long}", (long seq, SubmitListingRequest body, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.UpdateAsync(Id(http), seq, body, http, ct))
            .WithName("UpdateListing")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        my.MapDelete("/listings/{seq:long}", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.DeleteAsync(Id(http), seq, ct))
            .WithName("DeleteListing")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        my.MapPost("/listings/{seq:long}/bump", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.BumpAsync(Id(http), seq, ct))
            .WithName("BumpListing")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        my.MapPost("/listings/{seq:long}/sold", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.MarkSoldAsync(Id(http), seq, ct))
            .WithName("MarkListingSold")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        my.MapPost("/listings/{seq:long}/hide", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.HideAsync(Id(http), seq, ct))
            .WithName("HideListing")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        my.MapPost("/listings/{seq:long}/show", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.ShowAsync(Id(http), seq, ct))
            .WithName("ShowListing")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        my.MapPost("/listings/{seq:long}/renew", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.RenewAsync(Id(http), seq, ct))
            .WithName("RenewListing")
            .WithSummary("Tin hết hạn: người bán xác nhận \"Còn hàng\" để hiện lại thêm một kỳ.")
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        // Nháp tự lưu: tin mới (/my/drafts/new) và tin đang sửa (/my/listings/{seq}/draft).
        my.MapGet("/drafts/new", (HttpContext http, SellerListingsService s, CancellationToken ct) => s.GetDraftAsync(Id(http), null, ct))
            .WithName("GetNewListingDraft");
        my.MapPut("/drafts/new", (SaveDraftRequest body, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.SaveDraftAsync(Id(http), null, body, ct))
            .WithName("SaveNewListingDraft");
        my.MapDelete("/drafts/new", (HttpContext http, SellerListingsService s, CancellationToken ct) => s.DeleteDraftAsync(Id(http), null, ct))
            .WithName("DeleteNewListingDraft");
        my.MapPut("/listings/{seq:long}/draft", (long seq, SaveDraftRequest body, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.SaveDraftAsync(Id(http), seq, body, ct))
            .WithName("SaveListingEditDraft");
        my.MapDelete("/listings/{seq:long}/draft", (long seq, HttpContext http, SellerListingsService s, CancellationToken ct) =>
                s.DeleteDraftAsync(Id(http), seq, ct))
            .WithName("DeleteListingEditDraft");
    }

    private static Guid Id(HttpContext http) => http.User.UserId()!.Value;


    private static async ValueTask<object?> NoStore(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        ctx.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(ctx);
    }
}

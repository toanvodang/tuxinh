using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace TuXinh.SharedKernel.Http;

public static class HttpCachingExtensions
{
    /// <summary>
    /// Gắn Cache-Control công khai để Cloudflare/trình duyệt cache. Chỉ dùng cho dữ liệu không phụ thuộc người dùng.
    /// stale-while-revalidate: CDN trả bản cũ ngay trong lúc lấy bản mới, người dùng không phải chờ.
    /// </summary>
    public static TBuilder WithPublicCache<TBuilder>(this TBuilder builder, int maxAgeSeconds, int staleSeconds = 60)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            context.HttpContext.Response.OnStarting(state =>
            {
                var response = (HttpResponse)state;
                if (response.StatusCode == StatusCodes.Status200OK)
                {
                    response.Headers.CacheControl =
                        $"public, max-age={maxAgeSeconds}, s-maxage={maxAgeSeconds}, stale-while-revalidate={staleSeconds}";
                }

                return Task.CompletedTask;
            }, context.HttpContext.Response);
            return result;
        });
        return builder;
    }
}

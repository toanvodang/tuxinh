using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Http;

namespace TuXinh.Api.Hosting;

internal static class SecurityExtensions
{
    private const string CorsPolicy = "web";

    public static void AddApiSecurity(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;

        // IP thật của người dùng: chỉ tin header từ proxy đã khai báo (Nginx/Caddy trên cùng máy, hoặc dải IP Cloudflare).
        // Không khai báo đúng thì kẻ gian tự gửi X-Forwarded-For giả để lách rate limit.
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Clear();
            foreach (var proxy in config.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? ["127.0.0.1", "::1"])
            {
                if (IPAddress.TryParse(proxy, out var ip))
                {
                    o.KnownProxies.Add(ip);
                }
            }

            foreach (var network in config.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [])
            {
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        builder.Services.AddCors(o => o.AddPolicy(CorsPolicy, p => p
            .WithOrigins(config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
            .WithHeaders("Content-Type", "Authorization", AuthConstants.CsrfHeader)
            .AllowCredentials()
            .SetPreflightMaxAge(TimeSpan.FromHours(1))));

        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await TypedResults.Problem(
                    title: "Bạn thao tác quá nhanh, vui lòng thử lại sau ít phút.",
                    statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context.HttpContext);
            };

            // Giới hạn chung theo IP cho mọi request. Một server: đếm trong RAM. Nhiều server: chuyển sang Redis.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                RateLimitPartition.GetTokenBucketLimiter(ClientKey(http), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 300,
                    TokensPerPeriod = 300,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            o.AddPolicy(RateLimitPolicies.Events, http =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(http), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromMinutes(1),
                }));

            o.AddPolicy(RateLimitPolicies.Login, http =>
                RateLimitPartition.GetSlidingWindowLimiter(ClientKey(http), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                }));

            // Người đã đăng nhập đếm theo tài khoản (không bị người lạ dùng chung IP 4G làm hết lượt),
            // khách đếm theo IP. Bot muốn cào số phải tạo nhiều tài khoản → dễ phát hiện.
            o.AddPolicy(RateLimitPolicies.Contact, http =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    http.User.UserId() is { } userId ? $"u:{userId}" : $"ip:{ClientKey(http)}",
                    _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
                    }));

            o.AddPolicy(RateLimitPolicies.UserWrite, http =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    http.User.UserId() is { } userId ? $"u:{userId}" : $"ip:{ClientKey(http)}",
                    _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
                    }));

            o.AddPolicy(RateLimitPolicies.Sensitive, http =>
                RateLimitPartition.GetSlidingWindowLimiter(ClientKey(http), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                }));
        });

        if (!builder.Environment.IsDevelopment())
        {
            builder.Services.AddHsts(o =>
            {
                o.MaxAge = TimeSpan.FromDays(365);
                o.IncludeSubDomains = true;
                o.Preload = true;
            });
        }
    }

    public static void UseApiSecurity(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseExceptionHandler();
        app.UseStatusCodePages();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Cross-Origin-Resource-Policy"] = "same-site";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            // API chỉ trả JSON: cấm mọi tài nguyên. Trang tài liệu API (Scalar) chỉ có ở dev nên được miễn.
            if (!context.Request.Path.StartsWithSegments("/scalar") && !context.Request.Path.StartsWithSegments("/jobs"))
            {
                headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            }

            await next();
        });

        app.UseCors(CorsPolicy);

        // Chống CSRF (đăng nhập bằng cookie): request ghi phải có header tự đặt. Trang web lạ muốn gửi header này sang API
        // phải qua preflight CORS — bị chặn vì không nằm trong Cors:AllowedOrigins; form HTML thì không đặt được header.
        // App mobile (Authorization: Bearer / X-Auth-Mode: token) không dùng cookie nên không bị ảnh hưởng.
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method)
                && (request.Cookies.ContainsKey(AuthConstants.AccessCookie) || request.Cookies.ContainsKey(AuthConstants.RefreshCookie)
                    || request.Path.StartsWithSegments("/api/v1/auth"))
                && !request.Headers.ContainsKey(AuthConstants.CsrfHeader)
                && !request.Headers.ContainsKey("X-Auth-Mode"))
            {
                await TypedResults.Problem(
                    title: "Yêu cầu không hợp lệ. Vui lòng tải lại trang.",
                    statusCode: StatusCodes.Status403Forbidden,
                    extensions: new Dictionary<string, object?> { ["code"] = "csrf" }).ExecuteAsync(context);
                return;
            }

            await next();
        });

        // Xác thực trước rate limiter: chính sách Contact cần biết người đang đăng nhập để đếm theo tài khoản.
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
    }

    private static string ClientKey(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

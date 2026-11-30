using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using TuXinh.SharedKernel.Auth;

namespace TuXinh.Modules.Users.Infrastructure;

/// <summary>
/// Web giữ token trong cookie HttpOnly (JavaScript không đọc được → XSS không lấy được token), SameSite=Lax.
/// Web (www.) và API (api.) cùng tên miền gốc nên là "same-site": trình duyệt gửi cookie khi web gọi API.
/// App mobile không dùng cookie mà nhận token trong body (header X-Auth-Mode: token).
/// </summary>
internal sealed class AuthCookies(IWebHostEnvironment env)
{
    public const string RefreshPath = "/api/v1/auth";

    public void Set(HttpContext http, string accessToken, string refreshToken, DateTimeOffset sessionExpiresAt)
    {
        // Cookie access sống bằng phiên (không phải 15 phút): JWT hết hạn thì API trả 401 và web biết để làm mới,
        // thay vì cookie biến mất và request bị coi như khách.
        http.Response.Cookies.Append(AuthConstants.AccessCookie, accessToken, Options(http, "/", sessionExpiresAt));
        // Refresh token chỉ gửi tới các endpoint /auth, không đi kèm mọi request.
        http.Response.Cookies.Append(AuthConstants.RefreshCookie, refreshToken, Options(http, RefreshPath, sessionExpiresAt));
    }

    public void Clear(HttpContext http)
    {
        http.Response.Cookies.Delete(AuthConstants.AccessCookie, Options(http, "/", null));
        http.Response.Cookies.Delete(AuthConstants.RefreshCookie, Options(http, RefreshPath, null));
    }

    public CookieOptions Options(HttpContext http, string path, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        // Dev chạy http://localhost; mọi môi trường khác bắt buộc HTTPS.
        Secure = http.Request.IsHttps || !env.IsDevelopment(),
        SameSite = SameSiteMode.Lax,
        Path = path,
        Expires = expires,
        IsEssential = true,
    };
}

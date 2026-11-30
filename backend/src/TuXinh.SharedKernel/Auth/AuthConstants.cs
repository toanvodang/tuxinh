using System.Security.Claims;

namespace TuXinh.SharedKernel.Auth;

public static class AuthConstants
{
    /// <summary>Id người dùng trong JWT. Tắt MapInboundClaims nên giữ nguyên tên "sub".</summary>
    public const string SubjectClaim = "sub";

    /// <summary>Id phiên đăng nhập (một thiết bị/trình duyệt) — để đăng xuất từ xa.</summary>
    public const string SessionClaim = "sid";

    /// <summary>
    /// Chống CSRF cho đăng nhập bằng cookie: request ghi (POST/PUT/PATCH/DELETE) mang cookie đăng nhập phải có header này.
    /// Trang web lạ không tự gửi được header tuỳ ý sang API (CORS chặn preflight), form HTML thì không đặt được header.
    /// </summary>
    public const string CsrfHeader = "X-Requested-With";

    public const string AccessCookie = "tx_at";
    public const string RefreshCookie = "tx_rt";
}

public static class ClaimsPrincipalExtensions
{
    /// <summary>Id người dùng đã đăng nhập, null nếu khách.</summary>
    public static Guid? UserId(this ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && Guid.TryParse(user.FindFirst(AuthConstants.SubjectClaim)?.Value, out var id) ? id : null;

    public static Guid? SessionId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(AuthConstants.SessionClaim)?.Value, out var id) ? id : null;
}

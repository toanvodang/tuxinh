using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using TuXinh.Modules.Users.Application;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Http;

namespace TuXinh.Modules.Users;

/// <summary>/api/v1/auth: đăng ký, đăng nhập, làm mới phiên, đăng xuất, xác thực email, quên mật khẩu, Facebook/Zalo.</summary>
internal static class AuthEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        auth.MapPost("/register", (RegisterRequest body, HttpContext http, AuthService s, CancellationToken ct) => s.RegisterAsync(body, http, ct))
            .WithName("Register")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        auth.MapPost("/login", (LoginRequest body, HttpContext http, AuthService s, CancellationToken ct) => s.LoginAsync(body, http, ct))
            .WithName("Login")
            .RequireRateLimiting(RateLimitPolicies.Login);

        auth.MapPost("/refresh", (RefreshRequest? body, HttpContext http, AuthService s, CancellationToken ct) => s.RefreshAsync(body, http, ct))
            .WithName("RefreshSession")
            .WithSummary("Web: refresh token trong cookie. App: gửi refreshToken trong body kèm header X-Auth-Mode: token.");

        auth.MapPost("/logout", (RefreshRequest? body, HttpContext http, AuthService s, CancellationToken ct) => s.LogoutAsync(http, body, ct))
            .WithName("Logout");

        auth.MapPost("/verify-email", (TokenRequest body, AuthService s, CancellationToken ct) => s.VerifyEmailAsync(body, ct))
            .WithName("VerifyEmail")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        auth.MapPost("/verify-email/resend", (HttpContext http, AuthService s, CancellationToken ct) => s.ResendVerificationAsync(http.User.UserId()!.Value, ct))
            .WithName("ResendVerificationEmail")
            .RequireAuthorization()
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        auth.MapPost("/forgot-password", (EmailRequest body, AuthService s, CancellationToken ct) => s.ForgotPasswordAsync(body, ct))
            .WithName("ForgotPassword")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        auth.MapPost("/reset-password", (ResetPasswordRequest body, AuthService s, CancellationToken ct) => s.ResetPasswordAsync(body, ct))
            .WithName("ResetPassword")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        auth.MapGet("/providers", (AuthService s) => TypedResults.Ok(s.EnabledProviders()))
            .WithName("GetLoginProviders")
            .WithSummary("Nút đăng nhập mạng xã hội đang bật (đã cấu hình App ID/Secret).");

        // Trình duyệt mở thẳng link này (không phải fetch): GET để chuyển trang sang Facebook/Zalo.
        auth.MapGet("/external/{provider}", (string provider, string? returnUrl, string? mode, HttpContext http, AuthService s) =>
                s.StartExternal(provider, returnUrl, mode, http))
            .WithName("StartExternalLogin")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        auth.MapGet("/external/{provider}/callback", (string provider, string? code, string? state, string? error, HttpContext http, AuthService s, CancellationToken ct) =>
                s.ExternalCallbackAsync(provider, code, state, error, http, ct))
            .WithName("ExternalLoginCallback")
            .ExcludeFromDescription();

        auth.MapGet("/external/signup", (string ticket, AuthService s, CancellationToken ct) => s.GetExternalSignupAsync(ticket, ct))
            .WithName("GetExternalSignup");

        auth.MapPost("/external/complete", (ExternalCompleteRequest body, HttpContext http, AuthService s, CancellationToken ct) =>
                s.CompleteExternalSignupAsync(body, http, ct))
            .WithName("CompleteExternalSignup")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);
    }
}

/// <summary>/api/v1/me: tài khoản của người đang đăng nhập. Không bao giờ cache (Cache-Control: no-store).</summary>
internal static class MeEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("Me").RequireAuthorization()
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(ctx);
            });

        me.MapGet("/", async (HttpContext http, MeQueries q, CancellationToken ct) => TypedResults.Ok(await q.GetAsync(Id(http), ct)))
            .WithName("GetMe");

        me.MapPut("/profile", (UpdateProfileRequest body, HttpContext http, MeService s, CancellationToken ct) => s.UpdateProfileAsync(Id(http), body, ct))
            .WithName("UpdateProfile");

        me.MapPut("/settings", (UpdateSettingsRequest body, HttpContext http, MeService s, CancellationToken ct) => s.UpdateSettingsAsync(Id(http), body, ct))
            .WithName("UpdateSettings");

        me.MapPost("/password", (ChangePasswordRequest body, HttpContext http, MeService s, CancellationToken ct) =>
                s.ChangePasswordAsync(Id(http), http.User.SessionId(), body, ct))
            .WithName("ChangePassword")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        me.MapPost("/email", (ChangeEmailRequest body, HttpContext http, MeService s, CancellationToken ct) => s.ChangeEmailAsync(Id(http), body, ct))
            .WithName("ChangeEmail")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        me.MapGet("/sessions", async (HttpContext http, MeService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetSessionsAsync(Id(http), http.User.SessionId(), ct)))
            .WithName("GetSessions");

        me.MapDelete("/sessions/{id:guid}", (Guid id, HttpContext http, MeService s, CancellationToken ct) => s.RevokeSessionAsync(Id(http), id, ct))
            .WithName("RevokeSession");

        me.MapPost("/sessions/revoke-others", (HttpContext http, MeService s, CancellationToken ct) =>
                s.RevokeOtherSessionsAsync(Id(http), http.User.SessionId(), ct))
            .WithName("RevokeOtherSessions");

        me.MapGet("/audit", async (long? before, HttpContext http, MeService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetAuditAsync(Id(http), before, ct)))
            .WithName("GetAuditLog");

        me.MapDelete("/logins/{provider}", (string provider, HttpContext http, MeService s, CancellationToken ct) => s.UnlinkAsync(Id(http), provider, ct))
            .WithName("UnlinkLogin");

        me.MapPost("/avatar", (IFormFile? file, HttpContext http, MeService s, CancellationToken ct) => s.UploadAvatarAsync(Id(http), file, ct))
            .WithName("UploadAvatar")
            .DisableAntiforgery() // chống CSRF bằng header X-Requested-With (middleware chung)
            .WithMetadata(new RequestSizeLimitAttribute(12 * 1024 * 1024))
            .RequireRateLimiting(RateLimitPolicies.UserWrite);

        me.MapDelete("/avatar", (HttpContext http, MeService s, CancellationToken ct) => s.DeleteAvatarAsync(Id(http), ct))
            .WithName("DeleteAvatar");

        me.MapPost("/consents", (AcceptConsentsRequest body, HttpContext http, MeService s, CancellationToken ct) => s.AcceptConsentsAsync(Id(http), body, ct))
            .WithName("AcceptConsents");

        // Xác thực 2 lớp (bắt buộc với tài khoản quản trị, mục 7.1).
        var mfa = me.MapGroup("/2fa").WithTags("Two-factor");

        mfa.MapGet("/", async (HttpContext http, TwoFactorService s, CancellationToken ct) =>
                TypedResults.Ok(await s.GetStatusAsync(Id(http), http.User.SessionId(), ct)))
            .WithName("GetTwoFactorStatus");

        mfa.MapPost("/setup", (HttpContext http, TwoFactorService s, CancellationToken ct) => s.SetupAsync(Id(http), ct))
            .WithName("BeginTwoFactorSetup")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        mfa.MapPost("/enable", (EnableTwoFactorRequest body, HttpContext http, TwoFactorService s, CancellationToken ct) =>
                s.EnableAsync(Id(http), http.User.SessionId()!.Value, body, ct))
            .WithName("EnableTwoFactor")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        mfa.MapPost("/verify", (VerifyTwoFactorRequest body, HttpContext http, TwoFactorService s, CancellationToken ct) =>
                s.VerifyAsync(Id(http), http.User.SessionId()!.Value, body, ct))
            .WithName("VerifyTwoFactor")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);

        mfa.MapPost("/recovery-codes", (HttpContext http, TwoFactorService s, CancellationToken ct) =>
                s.RegenerateRecoveryCodesAsync(Id(http), http.User.SessionId()!.Value, ct))
            .WithName("RegenerateRecoveryCodes")
            .RequireRateLimiting(RateLimitPolicies.Sensitive);
    }

    private static Guid Id(HttpContext http) => http.User.UserId()!.Value;
}

/// <summary>/api/v1/admin/users: quản lý người dùng (mục 7.2). Kiểm duyệt viên: xem, khoá tạm thời, huy hiệu; quản trị viên: thêm vai trò, 2FA.</summary>
internal static class AdminUsersEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var users = api.MapGroup("/admin/users").WithTags("Admin: users")
            .RequireAuthorization(AdminPolicies.Moderation)
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(ctx);
            });

        users.MapGet("/", async (string? q, string? status, string? role, int? page, AdminUsersService s, CancellationToken ct) =>
                TypedResults.Ok(await s.SearchAsync(q, status, role, page ?? 1, ct)))
            .WithName("AdminSearchUsers")
            .WithSummary("Tìm theo email (có @), SĐT (chỉ số), tên đăng nhập hoặc tên hiển thị. status: active|locked; role: any|admin|moderator|editor.");

        users.MapGet("/{id:guid}", async Task<IResult> (Guid id, AdminUsersService s, CancellationToken ct) =>
                await s.GetAsync(id, ct) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound())
            .WithName("AdminGetUser");

        users.MapPost("/{id:guid}/lock", async (Guid id, LockUserRequest body, HttpContext http, AdminUsersService s,
                    Infrastructure.AdminAccess access, CancellationToken ct) =>
                await s.LockAsync(Id(http), await RoleAsync(http, access, ct), id, body, ct))
            .WithName("AdminLockUser");

        users.MapPost("/{id:guid}/unlock", (Guid id, AdminUsersService s, CancellationToken ct) => s.UnlockAsync(id, ct))
            .WithName("AdminUnlockUser");

        users.MapPut("/{id:guid}/badges", (Guid id, SetBadgesRequest body, AdminUsersService s, CancellationToken ct) => s.SetBadgesAsync(id, body, ct))
            .WithName("AdminSetUserBadges");

        users.MapPut("/{id:guid}/role", (Guid id, SetRoleRequest body, HttpContext http, AdminUsersService s, CancellationToken ct) =>
                s.SetRoleAsync(Id(http), id, body, ct))
            .WithName("AdminSetUserRole")
            .RequireAuthorization(AdminPolicies.System);

        users.MapPost("/{id:guid}/reset-2fa", (Guid id, HttpContext http, AdminUsersService s, CancellationToken ct) =>
                s.ResetTwoFactorAsync(Id(http), id, ct))
            .WithName("AdminResetUserTwoFactor")
            .RequireAuthorization(AdminPolicies.System);
    }

    private static Guid Id(HttpContext http) => http.User.UserId()!.Value;

    private static async Task<string> RoleAsync(HttpContext http, Infrastructure.AdminAccess access, CancellationToken ct) =>
        (await access.GetAsync(Id(http), http.User.SessionId()!.Value, ct))?.Role ?? string.Empty;
}

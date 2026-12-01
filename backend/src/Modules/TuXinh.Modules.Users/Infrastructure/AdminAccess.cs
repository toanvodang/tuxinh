using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Auth;

namespace TuXinh.Modules.Users.Infrastructure;

internal sealed record AdminAccessInfo(string? Role, bool TwoFactorEnabled, DateTimeOffset? MfaAt);

/// <summary>
/// Vai trò + trạng thái 2FA của phiên đang gọi. Nhớ 30 giây trong RAM (trang quản trị gọi nhiều request liên tiếp);
/// thao tác đổi vai trò / xác thực 2FA gọi <see cref="Forget"/> để có hiệu lực ngay trên server này.
/// </summary>
internal sealed class AdminAccess(AppDbContext db, IMemoryCache cache)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    public async Task<AdminAccessInfo?> GetAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var key = Key(sessionId);
        if (cache.TryGetValue(key, out AdminAccessInfo? info))
        {
            return info;
        }

        info = await db.Set<UserSession>().AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .Join(db.Set<User>().Where(u => u.Status == UserStatus.Active), s => s.UserId, u => u.Id,
                (s, u) => new AdminAccessInfo(u.AdminRole, u.TotpEnabledAt != null, s.MfaAt))
            .FirstOrDefaultAsync(ct);
        cache.Set(key, info, CacheFor);
        return info;
    }

    public void Forget(Guid sessionId) => cache.Remove(Key(sessionId));

    /// <summary>Quên mọi phiên của một tài khoản (đổi vai trò, đặt lại 2FA).</summary>
    public async Task ForgetUserAsync(Guid userId, CancellationToken ct)
    {
        foreach (var id in await db.Set<UserSession>().Where(s => s.UserId == userId && s.RevokedAt == null).Select(s => s.Id).ToListAsync(ct))
        {
            Forget(id);
        }
    }

    private static string Key(Guid sessionId) => $"admin-access:{sessionId}";
}

internal sealed class AdminRoleRequirement(string[] roles) : IAuthorizationRequirement
{
    public string[] Roles { get; } = roles;
}

/// <summary>Mã lỗi trả cho giao diện quản trị để biết chuyển sang màn hình nào.</summary>
internal static class AdminAccessCodes
{
    public const string Forbidden = "admin_forbidden";
    public const string MfaSetupRequired = "mfa_setup_required";
    public const string MfaRequired = "mfa_required";
}

/// <summary>
/// Chính sách quản trị (mục 7.1): đúng vai trò VÀ phiên hiện tại đã nhập mã 2FA trong vòng N giờ (cấu hình admin.mfa_hours).
/// Mật khẩu bị lộ không đủ để vào trang quản trị.
/// </summary>
internal sealed class AdminRoleHandler(AdminAccess access, IAppSettings settings, TimeProvider clock)
    : AuthorizationHandler<AdminRoleRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminRoleRequirement requirement)
    {
        var http = context.Resource as HttpContext;
        var ct = http?.RequestAborted ?? CancellationToken.None;
        if (context.User.UserId() is not { } userId || context.User.SessionId() is not { } sessionId)
        {
            return; // chưa đăng nhập → 401 do JwtBearer
        }

        var info = await access.GetAsync(userId, sessionId, ct);
        if (info?.Role is null || !requirement.Roles.Contains(info.Role))
        {
            context.Fail(new AuthorizationFailureReason(this, AdminAccessCodes.Forbidden));
            return;
        }

        if (!info.TwoFactorEnabled)
        {
            context.Fail(new AuthorizationFailureReason(this, AdminAccessCodes.MfaSetupRequired));
            return;
        }

        var hours = await settings.GetAsync(SettingKeys.AdminMfaHours, 12, ct);
        if (info.MfaAt is not { } at || at.AddHours(Math.Clamp(hours, 1, 168)) < clock.GetUtcNow())
        {
            context.Fail(new AuthorizationFailureReason(this, AdminAccessCodes.MfaRequired));
            return;
        }

        context.Succeed(requirement);
    }
}

/// <summary>403 của endpoint quản trị kèm mã (cần cài 2FA / cần nhập mã / không đủ quyền) thay vì 403 trống.</summary>
internal sealed class AdminAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        var code = authorizeResult.Forbidden
            ? authorizeResult.AuthorizationFailure?.FailureReasons.Select(r => r.Message).FirstOrDefault(m => m.StartsWith("mfa_", StringComparison.Ordinal) || m == AdminAccessCodes.Forbidden)
            : null;
        if (code is null)
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        var title = code switch
        {
            AdminAccessCodes.MfaSetupRequired => "Tài khoản quản trị phải bật xác thực 2 lớp trước khi sử dụng.",
            AdminAccessCodes.MfaRequired => "Vui lòng nhập mã xác thực 2 lớp để tiếp tục.",
            _ => "Bạn không có quyền thực hiện thao tác này.",
        };
        await TypedResults.Problem(title: title, statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);
    }
}

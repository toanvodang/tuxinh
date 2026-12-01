using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Modules.Users.Domain;
using TuXinh.Modules.Users.Infrastructure;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Admin;
using TuXinh.SharedKernel.Auth;

namespace TuXinh.Modules.Users.Application;

public sealed record AdminUserRow(
    Guid Id,
    string DisplayName,
    string Username,
    string? Email,
    string? Phone,
    string Status,
    string? AdminRole,
    bool EmailVerified,
    bool PhoneVerified,
    bool IsFoundingSeller,
    bool TwoFactorEnabled,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LockedUntil,
    string? LockReason);

public sealed record AdminUserPage(IReadOnlyList<AdminUserRow> Items, int Total, int Page, int PageSize);

public sealed record AdminUserDetail(
    AdminUserRow User,
    string? AvatarUrl,
    string? Bio,
    string? ProvinceCode,
    DateTimeOffset? LockedAt,
    int ActiveSessions,
    DateTimeOffset? LastSeenAt,
    IReadOnlyList<string> Logins,
    IReadOnlyList<AuditEntryDto> RecentAudit);

/// <param name="Days">Số ngày khoá; null = vĩnh viễn (chỉ quản trị viên).</param>
public sealed record LockUserRequest(string Reason, int? Days);

public sealed record SetBadgesRequest(bool FoundingSeller);

public sealed record SetRoleRequest(string? Role);

/// <summary>Quản lý người dùng trong trang quản trị (mục 7.2). Mọi thao tác ghi nhật ký quản trị + nhật ký tài khoản.</summary>
internal sealed class AdminUsersService(
    AppDbContext db,
    AuthService auth,
    AuditLog audit,
    AdminAccess access,
    IAdminAuditLog adminAudit,
    IAccountNotifier notifier,
    TimeProvider clock)
{
    private const int PageSize = 50;

    /// <summary>Kiểm duyệt viên chỉ khoá tạm thời (mục 7.1), tối đa số ngày này.</summary>
    private const int ModeratorMaxLockDays = 30;

    public async Task<AdminUserPage> SearchAsync(string? q, string? status, string? role, int page, CancellationToken ct)
    {
        var query = db.Set<User>().AsNoTracking().Where(u => u.Status != UserStatus.Deleted);
        q = q?.Trim();
        if (!string.IsNullOrEmpty(q) && q.Length <= 100)
        {
            var digits = new string(q.Where(char.IsDigit).ToArray());
            if (q.Contains('@'))
            {
                var email = q.ToUpperInvariant();
                query = query.Where(u => u.EmailNormalized != null && u.EmailNormalized.Contains(email));
            }
            else if (digits.Length >= 6 && digits.Length == q.Count(c => !char.IsWhiteSpace(c) && c != '.' && c != '+'))
            {
                var phone = Validation.NormalizePhone(q) ?? digits;
                query = query.Where(u => u.Phone != null && u.Phone.Contains(phone));
            }
            else
            {
                var pattern = $"%{EscapeLike(q)}%";
                query = query.Where(u => EF.Functions.ILike(u.Username, pattern) || EF.Functions.ILike(u.DisplayName, pattern));
            }
        }

        query = status switch
        {
            "locked" => query.Where(u => u.Status == UserStatus.Locked),
            "active" => query.Where(u => u.Status == UserStatus.Active),
            _ => query,
        };
        if (role == "any")
        {
            query = query.Where(u => u.AdminRole != null);
        }
        else if (AdminRoles.IsValid(role))
        {
            query = query.Where(u => u.AdminRole == role);
        }

        page = Math.Max(1, page);
        var total = await query.CountAsync(ct);
        var items = await Project(query.OrderByDescending(u => u.CreatedAt).Skip((page - 1) * PageSize).Take(PageSize)).ToListAsync(ct);
        return new AdminUserPage(items, total, page, PageSize);
    }

    public async Task<AdminUserDetail?> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await Project(db.Set<User>().AsNoTracking().Where(u => u.Id == id)).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var u = await db.Set<User>().AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var now = clock.GetUtcNow();
        var sessions = await db.Set<UserSession>().AsNoTracking()
            .Where(s => s.UserId == id && s.RevokedAt == null && s.ExpiresAt > now)
            .Select(s => s.LastSeenAt)
            .ToListAsync(ct);
        var logins = await db.Set<UserLogin>().AsNoTracking().Where(l => l.UserId == id).Select(l => l.Provider).ToListAsync(ct);
        var recent = await db.Set<UserAuditEntry>().AsNoTracking()
            .Where(a => a.UserId == id)
            .OrderByDescending(a => a.Id)
            .Take(30)
            .ToListAsync(ct);

        return new AdminUserDetail(row, u.AvatarUrl, u.Bio, u.ProvinceCode, u.LockedAt, sessions.Count,
            sessions.Count == 0 ? null : sessions.Max(), logins,
            recent.Select(a => new AuditEntryDto(a.Action, a.Field, a.OldValue, a.NewValue, a.At, a.Ip, DeviceDescriber.Describe(a.UserAgent))).ToList());
    }

    public async Task<IResult> LockAsync(Guid actorId, string actorRole, Guid id, LockUserRequest body, CancellationToken ct)
    {
        var reason = body.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 5 or > 500)
        {
            return Invalid("reason", "Nhập lý do khoá (5–500 ký tự) — người dùng sẽ thấy lý do này.");
        }

        if (body.Days is null && actorRole != AdminRoles.Admin)
        {
            return Invalid("days", $"Kiểm duyệt viên chỉ khoá tạm thời, tối đa {ModeratorMaxLockDays} ngày.");
        }

        if (body.Days is { } d && (d < 1 || d > (actorRole == AdminRoles.Admin ? 3650 : ModeratorMaxLockDays)))
        {
            return Invalid("days", actorRole == AdminRoles.Admin ? "Số ngày từ 1 đến 3650." : $"Số ngày từ 1 đến {ModeratorMaxLockDays}.");
        }

        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == id && u.Status != UserStatus.Deleted, ct);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (user.Id == actorId)
        {
            return Conflict("Không thể tự khoá tài khoản của mình.");
        }

        if (user.AdminRole is not null && actorRole != AdminRoles.Admin)
        {
            return Conflict("Chỉ quản trị viên mới khoá được tài khoản quản trị.");
        }

        var now = clock.GetUtcNow();
        var before = new { status = user.Status.ToString(), user.LockedUntil, user.LockReason };
        DateTimeOffset? until = body.Days is { } days ? now.AddDays(days) : null;
        user.Lock(now, until, reason);
        await auth.RevokeAllSessionsAsync(user.Id, exceptSessionId: null, now, ct);
        audit.Add(user.Id, AuditActions.LockedByAdmin, "until", null, until?.ToString("O") ?? "permanent");
        adminAudit.Record("user.lock", "user", user.Id.ToString(), before, new { status = user.Status.ToString(), user.LockedUntil, user.LockReason }, reason);
        await db.SaveChangesAsync(ct);
        await access.ForgetUserAsync(user.Id, ct);

        var untilText = until is { } u ? $"đến {u.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}" : "vĩnh viễn";
        await notifier.NotifyAsync(user.Id, NoticeCategories.Account, "Tài khoản Tủ Xinh của bạn đã bị khoá",
            $"Tài khoản của bạn bị khoá {untilText}.\nLý do: {reason}\nTrong thời gian khoá, tin đăng của bạn tạm ẩn. Nếu bạn cho rằng đây là nhầm lẫn, hãy trả lời email này.",
            null, ct);
        return TypedResults.Ok(await GetAsync(user.Id, ct));
    }

    public async Task<IResult> UnlockAsync(Guid id, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == id && u.Status == UserStatus.Locked, ct);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        var before = new { status = user.Status.ToString(), user.LockedUntil, user.LockReason };
        user.Unlock(clock.GetUtcNow());
        audit.Add(user.Id, AuditActions.UnlockedByAdmin);
        adminAudit.Record("user.unlock", "user", user.Id.ToString(), before, new { status = user.Status.ToString() });
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync(user.Id, NoticeCategories.Account, "Tài khoản Tủ Xinh của bạn đã được mở khoá",
            "Tài khoản của bạn đã được mở khoá. Tin đăng bị tạm ẩn do khoá tài khoản đã hiển thị lại.", "/tin-cua-toi", ct);
        return TypedResults.Ok(await GetAsync(user.Id, ct));
    }

    public async Task<IResult> SetBadgesAsync(Guid id, SetBadgesRequest body, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == id && u.Status != UserStatus.Deleted, ct);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (user.IsFoundingSeller != body.FoundingSeller)
        {
            adminAudit.Record("user.badge", "user", user.Id.ToString(), new { foundingSeller = user.IsFoundingSeller }, new { body.FoundingSeller });
            user.IsFoundingSeller = body.FoundingSeller;
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.Ok(await GetAsync(user.Id, ct));
    }

    /// <summary>Cấp / thu hồi vai trò quản trị (chỉ quản trị viên). Người được cấp phải tự cài 2FA ở lần vào trang quản trị đầu tiên.</summary>
    public async Task<IResult> SetRoleAsync(Guid actorId, Guid id, SetRoleRequest body, CancellationToken ct)
    {
        var role = string.IsNullOrWhiteSpace(body.Role) ? null : body.Role.Trim();
        if (role is not null && !AdminRoles.IsValid(role))
        {
            return Invalid("role", "Vai trò không hợp lệ.");
        }

        if (id == actorId)
        {
            return Conflict("Không thể tự đổi vai trò của mình (tránh mất quyền quản trị cuối cùng).");
        }

        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == id && u.Status == UserStatus.Active, ct);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (role is not null && user.EmailVerifiedAt is null)
        {
            return Conflict("Tài khoản phải xác thực email trước khi được cấp quyền quản trị.");
        }

        if (user.AdminRole != role)
        {
            adminAudit.Record("user.role", "user", user.Id.ToString(), new { role = user.AdminRole }, new { role });
            audit.Add(user.Id, AuditActions.RoleChanged, "role", user.AdminRole, role);
            user.AdminRole = role;
            await db.SaveChangesAsync(ct);
            await access.ForgetUserAsync(user.Id, ct);
        }

        return TypedResults.Ok(await GetAsync(user.Id, ct));
    }

    /// <summary>Quản trị viên mất điện thoại và hết mã khôi phục: quản trị viên khác đặt lại 2FA, người đó cài lại từ đầu.</summary>
    public async Task<IResult> ResetTwoFactorAsync(Guid actorId, Guid id, CancellationToken ct)
    {
        if (id == actorId)
        {
            return Conflict("Không thể tự đặt lại 2FA của mình. Dùng mã khôi phục hoặc nhờ quản trị viên khác.");
        }

        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        user.ResetTotp();
        await db.Set<UserSession>().Where(s => s.UserId == id && s.MfaAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.MfaAt, (DateTimeOffset?)null), ct);
        audit.Add(user.Id, AuditActions.TwoFactorReset);
        adminAudit.Record("user.reset_2fa", "user", user.Id.ToString());
        await db.SaveChangesAsync(ct);
        await access.ForgetUserAsync(user.Id, ct);
        return TypedResults.NoContent();
    }

    private static IQueryable<AdminUserRow> Project(IQueryable<User> query) =>
        query.Select(u => new AdminUserRow(
            u.Id, u.DisplayName, u.Username, u.Email, u.Phone, u.Status.ToString(), u.AdminRole,
            u.EmailVerifiedAt != null, u.PhoneVerifiedAt != null, u.IsFoundingSeller, u.TotpEnabledAt != null,
            u.CreatedAt, u.LockedUntil, u.LockReason));

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static IResult Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult Conflict(string message) => AuthService.Problem(StatusCodes.Status409Conflict, message, "conflict");
}

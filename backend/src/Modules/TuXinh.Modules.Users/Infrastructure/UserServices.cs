using Hangfire;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuXinh.Modules.Users.Application;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Email;

namespace TuXinh.Modules.Users.Infrastructure;

internal sealed class AccountNotifier(AppDbContext db, IEmailQueue email, IOptions<AuthOptions> options, ILogger<AccountNotifier> logger)
    : IAccountNotifier
{
    public async Task NotifyAsync(Guid userId, string category, string subject, string message, string? linkPath, CancellationToken ct)
    {
        var user = await db.Set<User>().AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Email, Verified = u.EmailVerifiedAt != null, u.DisplayName, u.EmailOnListingStatus })
            .FirstOrDefaultAsync(ct);
        if (user?.Email is null || !user.Verified)
        {
            return; // Chưa có kênh nào khác (chuông thông báo: mốc 6).
        }

        var optional = category == NoticeCategories.ListingStatus;
        if (optional && !user.EmailOnListingStatus)
        {
            return;
        }

        var link = linkPath is null ? null : options.Value.WebBaseUrl.TrimEnd('/') + linkPath;
        var (s, html, text) = EmailTemplates.Notice(user.DisplayName, subject, message, link, optional);
        email.Enqueue(new EmailMessage(user.Email, s, html, text));
        logger.LogInformation("Notice {Category} queued for user {UserId}", category, userId);
    }
}

internal sealed class UserLookup(AppDbContext db) : IUserLookup
{
    public async Task<IReadOnlyDictionary<Guid, UserBrief>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, UserBrief>();
        }

        return await db.Set<User>().AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new UserBrief(u.Id, u.DisplayName, u.Username, u.Email, u.Status.ToString(), u.CreatedAt,
                u.EmailVerifiedAt != null, u.PhoneVerifiedAt != null, u.IsFoundingSeller, u.AvatarUrl))
            .ToDictionaryAsync(u => u.Id, ct);
    }

    public async Task<IReadOnlyList<Guid>> FindIdsAsync(string query, int limit, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length is 0 or > 100)
        {
            return [];
        }

        var upper = query.ToUpperInvariant();
        var lower = query.ToLowerInvariant();
        return await db.Set<User>().AsNoTracking()
            .Where(u => u.Username == lower || u.EmailNormalized == upper || u.Phone == query)
            .Select(u => u.Id)
            .Take(limit)
            .ToListAsync(ct);
    }
}

/// <summary>Khoá có thời hạn hết hạn → tự mở (mục 7.2). Phát sự kiện UserUnlocked để tin của người bán hiện lại.</summary>
internal sealed class UnlockExpiredAccountsJob(AppDbContext db, TimeProvider clock, ILogger<UnlockExpiredAccountsJob> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var expired = await db.Set<User>()
            .Where(u => u.Status == UserStatus.Locked && u.LockedUntil != null && u.LockedUntil <= now)
            .Take(500)
            .ToListAsync(ct);
        foreach (var user in expired)
        {
            user.Unlock(now);
            db.Add(new UserAuditEntry(user.Id, AuditActions.UnlockedByAdmin, now, null, "system", "reason", null, "expired"));
        }

        if (expired.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Unlocked {Count} accounts whose lock expired", expired.Count);
        }
    }
}

/// <summary>
/// Cấp vai trò quản trị viên đầu tiên (Auth:BootstrapAdminEmails) khi hệ thống chưa có quản trị viên nào.
/// Development: thêm 3 tài khoản quản trị mẫu (quản trị / kiểm duyệt / biên tập), mật khẩu chung tài khoản mẫu.
/// </summary>
internal sealed class AdminBootstrapSeeder(IOptions<AuthOptions> options, IPasswordHasher<User> hasher, ConsentService consents, TimeProvider clock,
    ILogger<AdminBootstrapSeeder> logger) : IDataSeeder
{
    public int Order => 25;

    public async Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (includeDemoData)
        {
            (string Email, string Name, string Username, string Role)[] staff =
            [
                ("quan-tri@example.com", "Quản trị Tủ Xinh", "quan-tri-tu-xinh", AdminRoles.Admin),
                ("kiem-duyet@example.com", "Kiểm duyệt viên", "kiem-duyet-vien", AdminRoles.Moderator),
                ("bien-tap@example.com", "Biên tập nội dung", "bien-tap-noi-dung", AdminRoles.Editor),
            ];
            var existing = await db.Set<User>().Where(u => u.Email != null && staff.Select(s => s.Email).Contains(u.Email)).Select(u => u.Email).ToListAsync(ct);
            foreach (var s in staff.Where(s => !existing.Contains(s.Email)))
            {
                var user = new User(s.Email, s.Name, s.Username, now) { EmailVerifiedAt = now, AdminRole = s.Role };
                user.PasswordHash = hasher.HashPassword(user, UsersDemoSeeder.DemoPassword);
                db.Add(user);
                await db.SaveChangesAsync(ct);
                var versions = await consents.CurrentVersionsAsync(ct);
                foreach (var doc in LegalDocuments.All)
                {
                    db.Add(new UserConsent(user.Id, doc, versions[doc], now, null, "demo-seed"));
                }

                await db.SaveChangesAsync(ct);
            }
        }

        var emails = options.Value.BootstrapAdminEmails.Select(User.NormalizeEmail).OfType<string>().ToList();
        if (emails.Count == 0 || await db.Set<User>().AnyAsync(u => u.AdminRole == AdminRoles.Admin, ct))
        {
            return;
        }

        var candidates = await db.Set<User>()
            .Where(u => u.EmailNormalized != null && emails.Contains(u.EmailNormalized) && u.EmailVerifiedAt != null && u.Status == UserStatus.Active)
            .ToListAsync(ct);
        foreach (var user in candidates)
        {
            user.AdminRole = AdminRoles.Admin;
            db.Add(new UserAuditEntry(user.Id, AuditActions.RoleChanged, now, null, "bootstrap", "role", null, AdminRoles.Admin));
            logger.LogWarning("Bootstrap: granted admin role to user {UserId}", user.Id);
        }

        await db.SaveChangesAsync(ct);
    }
}

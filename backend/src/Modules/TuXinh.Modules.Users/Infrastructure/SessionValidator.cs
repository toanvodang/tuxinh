using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;

namespace TuXinh.Modules.Users.Infrastructure;

/// <summary>
/// Kiểm tra phiên của JWT còn hiệu lực (chưa đăng xuất từ xa, tài khoản chưa bị khoá).
/// Nhớ kết quả 30 giây trong RAM: không thêm truy vấn DB cho mỗi request; thu hồi trên server này có hiệu lực ngay.
/// </summary>
internal sealed class SessionValidator(AppDbContext db, IMemoryCache cache, TimeProvider clock)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    public async Task<bool> IsActiveAsync(Guid sessionId, Guid userId, CancellationToken ct)
    {
        var key = CacheKey(sessionId);
        if (cache.TryGetValue(key, out bool active))
        {
            return active;
        }

        var now = clock.GetUtcNow();
        active = await db.Set<UserSession>().AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .Join(db.Set<User>().Where(u => u.Status == UserStatus.Active), s => s.UserId, u => u.Id, (s, u) => s.Id)
            .AnyAsync(ct);
        cache.Set(key, active, CacheFor);
        return active;
    }

    public void Forget(Guid sessionId) => cache.Remove(CacheKey(sessionId));

    private static string CacheKey(Guid sessionId) => $"session-active:{sessionId}";
}

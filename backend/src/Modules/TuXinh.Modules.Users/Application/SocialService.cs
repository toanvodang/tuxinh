using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Modules.Users.Domain;
using TuXinh.Modules.Users.Infrastructure;
using TuXinh.Persistence;

namespace TuXinh.Modules.Users.Application;

public sealed record SellerRelationDto(Guid UserId, bool Following, bool Blocked, int FollowerCount);

public sealed record RelatedUserDto(Guid Id, string Username, string DisplayName, string? AvatarUrl, DateTimeOffset Since);

public sealed record NotificationDto(long Id, string Category, string Title, string Body, string? LinkPath, DateTimeOffset CreatedAt, bool IsRead);

/// <param name="NextBefore">Truyền vào ?before= để lấy trang kế tiếp; null = hết.</param>
public sealed record NotificationsPage(IReadOnlyList<NotificationDto> Items, long? NextBefore, int Unread);

/// <param name="UpToId">Đánh dấu đã đọc mọi thông báo có Id ≤ giá trị này ("Đánh dấu tất cả đã đọc" theo những gì đang thấy).</param>
public sealed record MarkReadRequest(long? UpToId, IReadOnlyList<long>? Ids);

public sealed record UnsubscribeRequest(string Token);

public sealed record UnsubscribeInfo(string Category, string Label);

/// <summary>Theo dõi / chặn người dùng (mục 6.5, 6.6), chuông thông báo, hủy nhận email.</summary>
internal sealed class SocialService(AppDbContext db, UnsubscribeLinks unsubscribe, TimeProvider clock, ILogger<SocialService> logger)
{
    public const int MaxFollows = 1000;
    public const int MaxBlocks = 1000;
    private const int PageSize = 20;

    // ---------------------------------------------------------------- Theo dõi / chặn

    public async Task<IResult> RelationAsync(Guid me, string username, CancellationToken ct)
    {
        var target = await FindAsync(username, ct);
        return target is null ? TypedResults.NotFound() : TypedResults.Ok(await RelationDtoAsync(me, target.Value.Id, ct));
    }

    public async Task<IResult> FollowAsync(Guid me, string username, CancellationToken ct)
    {
        var target = await FindAsync(username, ct);
        if (target is not { Active: true } t)
        {
            return TypedResults.NotFound();
        }

        if (t.Id == me)
        {
            return Problem("Bạn không thể theo dõi chính mình.", "self");
        }

        if (await db.Set<UserBlock>().AnyAsync(b => (b.BlockerId == me && b.BlockedId == t.Id) || (b.BlockerId == t.Id && b.BlockedId == me), ct))
        {
            return Problem("Không theo dõi được người dùng này.", "blocked");
        }

        if (!await db.Set<UserFollow>().AnyAsync(f => f.FollowerId == me && f.SellerId == t.Id, ct))
        {
            if (await db.Set<UserFollow>().CountAsync(f => f.FollowerId == me, ct) >= MaxFollows)
            {
                return Problem($"Bạn chỉ theo dõi được tối đa {MaxFollows} người bán.", "limit");
            }

            db.Add(new UserFollow(me, t.Id, clock.GetUtcNow()));
            await SaveIgnoringDuplicateAsync(ct);
        }

        return TypedResults.Ok(await RelationDtoAsync(me, t.Id, ct));
    }

    public async Task<IResult> UnfollowAsync(Guid me, string username, CancellationToken ct)
    {
        var target = await FindAsync(username, ct);
        if (target is null)
        {
            return TypedResults.NotFound();
        }

        await db.Set<UserFollow>().Where(f => f.FollowerId == me && f.SellerId == target.Value.Id).ExecuteDeleteAsync(ct);
        return TypedResults.Ok(await RelationDtoAsync(me, target.Value.Id, ct));
    }

    /// <summary>Chặn: bỏ theo dõi cả hai chiều; người bị chặn không biết mình bị chặn (chỉ không lấy được SĐT).</summary>
    public async Task<IResult> BlockAsync(Guid me, string username, CancellationToken ct)
    {
        var target = await FindAsync(username, ct);
        if (target is null)
        {
            return TypedResults.NotFound();
        }

        var id = target.Value.Id;
        if (id == me)
        {
            return Problem("Bạn không thể chặn chính mình.", "self");
        }

        if (!await db.Set<UserBlock>().AnyAsync(b => b.BlockerId == me && b.BlockedId == id, ct))
        {
            if (await db.Set<UserBlock>().CountAsync(b => b.BlockerId == me, ct) >= MaxBlocks)
            {
                return Problem($"Bạn chỉ chặn được tối đa {MaxBlocks} người.", "limit");
            }

            db.Add(new UserBlock(me, id, clock.GetUtcNow()));
            await SaveIgnoringDuplicateAsync(ct);
            logger.LogInformation("User {UserId} blocked {BlockedId}", me, id);
        }

        await db.Set<UserFollow>()
            .Where(f => (f.FollowerId == me && f.SellerId == id) || (f.FollowerId == id && f.SellerId == me))
            .ExecuteDeleteAsync(ct);
        return TypedResults.Ok(await RelationDtoAsync(me, id, ct));
    }

    public async Task<IResult> UnblockAsync(Guid me, string username, CancellationToken ct)
    {
        var target = await FindAsync(username, ct);
        if (target is null)
        {
            return TypedResults.NotFound();
        }

        await db.Set<UserBlock>().Where(b => b.BlockerId == me && b.BlockedId == target.Value.Id).ExecuteDeleteAsync(ct);
        return TypedResults.Ok(await RelationDtoAsync(me, target.Value.Id, ct));
    }

    public async Task<List<RelatedUserDto>> FollowingAsync(Guid me, CancellationToken ct) =>
        (await db.Set<UserFollow>().AsNoTracking()
            .Where(f => f.FollowerId == me)
            .Join(db.Set<User>().Where(u => u.Status == UserStatus.Active), f => f.SellerId, u => u.Id,
                (f, u) => new { u.Id, u.Username, u.DisplayName, u.AvatarUrl, f.CreatedAt })
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct))
        .ConvertAll(x => new RelatedUserDto(x.Id, x.Username, x.DisplayName, x.AvatarUrl, x.CreatedAt));

    /// <summary>Danh sách đã chặn. Web dùng Id để ẩn thẻ tin của những người này trên các trang dùng chung cache.</summary>
    public async Task<List<RelatedUserDto>> BlocksAsync(Guid me, CancellationToken ct) =>
        (await db.Set<UserBlock>().AsNoTracking()
            .Where(b => b.BlockerId == me)
            .Join(db.Set<User>(), b => b.BlockedId, u => u.Id,
                (b, u) => new { u.Id, u.Username, u.DisplayName, u.AvatarUrl, b.CreatedAt })
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct))
        .ConvertAll(x => new RelatedUserDto(x.Id, x.Username, x.DisplayName, x.AvatarUrl, x.CreatedAt));

    // ---------------------------------------------------------------- Chuông thông báo

    public async Task<NotificationsPage> NotificationsAsync(Guid me, long? before, CancellationToken ct)
    {
        var query = db.Set<Notification>().AsNoTracking().Where(n => n.UserId == me);
        if (before is not null)
        {
            query = query.Where(n => n.Id < before);
        }

        var rows = await query.OrderByDescending(n => n.Id)
            .Take(PageSize + 1)
            .Select(n => new NotificationDto(n.Id, n.Category, n.Title, n.Body, n.LinkPath, n.CreatedAt, n.ReadAt != null))
            .ToListAsync(ct);
        long? next = null;
        if (rows.Count > PageSize)
        {
            rows.RemoveAt(PageSize);
            next = rows[^1].Id;
        }

        return new NotificationsPage(rows, next, await UnreadAsync(me, ct));
    }

    public Task<int> UnreadAsync(Guid me, CancellationToken ct) =>
        db.Set<Notification>().CountAsync(n => n.UserId == me && n.ReadAt == null, ct);

    public async Task<int> MarkReadAsync(Guid me, MarkReadRequest body, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var query = db.Set<Notification>().Where(n => n.UserId == me && n.ReadAt == null);
        if (body.Ids is { Count: > 0 } ids)
        {
            var list = ids.Take(100).ToList();
            query = query.Where(n => list.Contains(n.Id));
        }
        else if (body.UpToId is { } upTo)
        {
            query = query.Where(n => n.Id <= upTo);
        }
        else
        {
            return await UnreadAsync(me, ct);
        }

        await query.ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        return await UnreadAsync(me, ct);
    }

    // ---------------------------------------------------------------- Hủy nhận email

    public UnsubscribeInfo? Describe(string? token) =>
        unsubscribe.Read(token) is { } t ? new UnsubscribeInfo(t.Category, NoticeLabels.Of(t.Category)) : null;

    public async Task<IResult> UnsubscribeAsync(string? token, CancellationToken ct)
    {
        if (unsubscribe.Read(token) is not { } t)
        {
            return TypedResults.Problem(title: "Link hủy đăng ký không hợp lệ.", statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_token" });
        }

        var users = db.Set<User>().Where(u => u.Id == t.UserId);
        var all = t.Category == UnsubscribeLinks.All;
        var updated = await users.ExecuteUpdateAsync(s => s
            .SetProperty(u => u.EmailOnListingStatus, u => (all || t.Category == NoticeCategories.ListingStatus) ? false : u.EmailOnListingStatus)
            .SetProperty(u => u.EmailOnFollowedSeller, u => (all || t.Category == NoticeCategories.FollowedSeller) ? false : u.EmailOnFollowedSeller)
            .SetProperty(u => u.EmailOnFavoriteChange, u => (all || t.Category == NoticeCategories.FavoriteChange) ? false : u.EmailOnFavoriteChange)
            .SetProperty(u => u.EmailOnSavedSearch, u => (all || t.Category == NoticeCategories.SavedSearch) ? false : u.EmailOnSavedSearch), ct);
        if (updated == 0)
        {
            return TypedResults.NotFound();
        }

        db.Add(new UserAuditEntry(t.UserId, AuditActions.SettingsChanged, clock.GetUtcNow(), null, "unsubscribe-link", "email_notifications", null, $"off:{t.Category}"));
        await db.SaveChangesAsync(ct);
        logger.LogInformation("User {UserId} unsubscribed from {Category} via email link", t.UserId, t.Category);
        return TypedResults.Ok(new UnsubscribeInfo(t.Category, NoticeLabels.Of(t.Category)));
    }

    // ---------------------------------------------------------------- Phụ

    private async Task<(Guid Id, bool Active)?> FindAsync(string username, CancellationToken ct)
    {
        username = username.Trim().ToLowerInvariant();
        if (username.Length is 0 or > 40)
        {
            return null;
        }

        var u = await db.Set<User>().AsNoTracking()
            .Where(x => x.Username == username)
            .Select(x => new { x.Id, x.Status })
            .FirstOrDefaultAsync(ct);
        return u is null ? null : (u.Id, u.Status == UserStatus.Active);
    }

    private async Task<SellerRelationDto> RelationDtoAsync(Guid me, Guid target, CancellationToken ct) => new(
        target,
        await db.Set<UserFollow>().AnyAsync(f => f.FollowerId == me && f.SellerId == target, ct),
        await db.Set<UserBlock>().AnyAsync(b => b.BlockerId == me && b.BlockedId == target, ct),
        await db.Set<UserFollow>().CountAsync(f => f.SellerId == target, ct));

    /// <summary>Bấm 2 lần liên tiếp (2 tab) → khoá chính trùng: coi như đã xong.</summary>
    private async Task SaveIgnoringDuplicateAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
        }
    }

    private static ProblemHttpResult Problem(string title, string code) =>
        TypedResults.Problem(title: title, statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = code });
}

/// <summary>Cài đặt <see cref="IUserRelations"/> cho module khác (Listings: thông báo người theo dõi, chặn liên hệ).</summary>
internal sealed class UserRelations(AppDbContext db) : IUserRelations
{
    public async Task<IReadOnlyList<Guid>> GetFollowerIdsAsync(Guid sellerId, CancellationToken ct) =>
        await db.Set<UserFollow>().AsNoTracking()
            .Where(f => f.SellerId == sellerId)
            .Where(f => !db.Set<UserBlock>().Any(b => b.BlockerId == f.FollowerId && b.BlockedId == sellerId))
            .Join(db.Set<User>().Where(u => u.Status == UserStatus.Active), f => f.FollowerId, u => u.Id, (f, u) => u.Id)
            .ToListAsync(ct);

    public Task<bool> IsBlockedEitherWayAsync(Guid a, Guid b, CancellationToken ct) =>
        db.Set<UserBlock>().AnyAsync(x => (x.BlockerId == a && x.BlockedId == b) || (x.BlockerId == b && x.BlockedId == a), ct);

    public async Task<IReadOnlyList<Guid>> ExcludeBlockersAsync(IReadOnlyCollection<Guid> userIds, Guid sellerId, CancellationToken ct)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var blockers = await db.Set<UserBlock>().AsNoTracking()
            .Where(b => b.BlockedId == sellerId && userIds.Contains(b.BlockerId))
            .Select(b => b.BlockerId)
            .ToListAsync(ct);
        return userIds.Except(blockers).ToList();
    }
}

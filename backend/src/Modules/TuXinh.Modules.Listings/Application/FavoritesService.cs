using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Paging;

namespace TuXinh.Modules.Listings.Application;

public sealed record FavoriteState(bool Favorited, int FavoriteCount);

/// <summary>Lưu tin yêu thích (mục 6.5). Tin đã lưu mà đã bán / giảm giá → thông báo (xem EngagementEventHandlers).</summary>
internal sealed class FavoritesService(AppDbContext db, ListingCardFactory cards, TimeProvider clock)
{
    public const int MaxFavorites = 500;
    private const int PageSize = 24;
    private const string CursorSort = "favorited";

    // Tin đã lưu vẫn hiện khi đã bán / hết hạn (người mua biết món đó đã hết); ẩn / gỡ / xoá thì không hiện.
    private static readonly ListingStatus[] Visible = [ListingStatus.Active, ListingStatus.Sold, ListingStatus.Expired];

    public async Task<IResult> AddAsync(Guid userId, long seq, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().AsNoTracking()
            .Where(l => l.Seq == seq && l.Status == ListingStatus.Active)
            .Select(l => new { l.Id, l.SellerId })
            .FirstOrDefaultAsync(ct);
        if (listing is null)
        {
            return TypedResults.NotFound();
        }

        if (listing.SellerId == userId)
        {
            return Problem("Đây là tin của bạn.", "own_listing");
        }

        if (await db.Set<ListingFavorite>().CountAsync(f => f.UserId == userId, ct) >= MaxFavorites)
        {
            return Problem($"Bạn đã lưu tối đa {MaxFavorites} tin. Bỏ bớt tin cũ để lưu thêm.", "limit");
        }

        // Một câu lệnh: thêm nếu chưa có, chỉ khi thêm thật mới tăng bộ đếm (bấm 2 lần không đếm đôi).
        var hour = HourStart(clock.GetUtcNow());
        await db.Database.ExecuteSqlRawAsync(
            """
            WITH added AS (
                INSERT INTO listings.listing_favorites (user_id, listing_id, created_at)
                VALUES (@user, @listing, @now)
                ON CONFLICT DO NOTHING
                RETURNING listing_id
            ), counted AS (
                UPDATE listings.listings SET favorite_count = favorite_count + 1
                WHERE id IN (SELECT listing_id FROM added)
                RETURNING id
            )
            INSERT INTO listings.listing_activity_hourly (listing_id, hour_start, views, favorites, contacts)
            SELECT id, @hour, 0, 1, 0 FROM counted
            ON CONFLICT (listing_id, hour_start) DO UPDATE SET favorites = listing_activity_hourly.favorites + 1
            """,
            [new NpgsqlParameter("user", userId), new NpgsqlParameter("listing", listing.Id),
             new NpgsqlParameter("now", clock.GetUtcNow()), new NpgsqlParameter("hour", hour)],
            ct);
        return TypedResults.Ok(await StateAsync(userId, listing.Id, ct));
    }

    public async Task<IResult> RemoveAsync(Guid userId, long seq, CancellationToken ct)
    {
        var listingId = await db.Set<Listing>().AsNoTracking().Where(l => l.Seq == seq).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);
        if (listingId is null)
        {
            return TypedResults.NotFound();
        }

        await db.Database.ExecuteSqlRawAsync(
            """
            WITH removed AS (
                DELETE FROM listings.listing_favorites WHERE user_id = @user AND listing_id = @listing RETURNING listing_id
            )
            UPDATE listings.listings SET favorite_count = GREATEST(favorite_count - 1, 0)
            WHERE id IN (SELECT listing_id FROM removed)
            """,
            [new NpgsqlParameter("user", userId), new NpgsqlParameter("listing", listingId.Value)],
            ct);
        return TypedResults.Ok(await StateAsync(userId, listingId.Value, ct));
    }

    /// <summary>Seq các tin đã lưu: web tô đỏ trái tim trên mọi thẻ tin (trang dùng chung cache nên không biết ai đang xem).</summary>
    public Task<List<long>> SeqsAsync(Guid userId, CancellationToken ct) =>
        db.Set<ListingFavorite>().AsNoTracking()
            .Where(f => f.UserId == userId)
            .Join(db.Set<Listing>(), f => f.ListingId, l => l.Id, (f, l) => l.Seq)
            .ToListAsync(ct);

    public async Task<CursorPage<ListingCard>> PageAsync(Guid userId, string? cursor, CancellationToken ct)
    {
        var favorites = db.Set<ListingFavorite>().AsNoTracking().Where(f => f.UserId == userId);
        if (KeysetCursor.TryDecode(cursor, CursorSort) is { } c
            && long.TryParse(c.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
        {
            var before = new DateTimeOffset(ticks, TimeSpan.Zero);
            favorites = favorites.Where(f => f.CreatedAt < before);
        }

        var rows = await favorites
            .Join(db.Set<Listing>().Where(l => Visible.Contains(l.Status)), f => f.ListingId, l => l.Id, (f, l) => new { f.CreatedAt, l.Seq })
            .OrderByDescending(x => x.CreatedAt)
            .Take(PageSize + 1)
            .ToListAsync(ct);
        string? next = null;
        if (rows.Count > PageSize)
        {
            rows.RemoveAt(PageSize);
            next = new KeysetCursor(CursorSort, rows[^1].CreatedAt.UtcTicks.ToString(CultureInfo.InvariantCulture)).Encode();
        }

        var items = await cards.LoadBySeqsAsync(db.Set<Listing>(), rows.Select(r => r.Seq).ToList(), ct);
        return new CursorPage<ListingCard>(items, next);
    }

    private async Task<FavoriteState> StateAsync(Guid userId, Guid listingId, CancellationToken ct) => new(
        await db.Set<ListingFavorite>().AnyAsync(f => f.UserId == userId && f.ListingId == listingId, ct),
        await db.Set<Listing>().Where(l => l.Id == listingId).Select(l => l.FavoriteCount).FirstAsync(ct));

    private static DateTimeOffset HourStart(DateTimeOffset t) => new(t.Year, t.Month, t.Day, t.Hour, 0, 0, TimeSpan.Zero);

    private static IResult Problem(string title, string code) =>
        TypedResults.Problem(title: title, statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = code });
}

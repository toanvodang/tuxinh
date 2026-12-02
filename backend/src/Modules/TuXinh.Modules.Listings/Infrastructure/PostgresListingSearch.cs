using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using Npgsql;
using NpgsqlTypes;
using TuXinh.Modules.Listings.Application;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Paging;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Listings.Infrastructure;

/// <summary>
/// Tìm kiếm trên PostgreSQL. Phần lọc viết SQL có tham số (không nối chuỗi giá trị người dùng) để kiểm soát chắc chắn
/// index nào được dùng: JSONB @> (GIN), ILIKE trên cột đã bỏ dấu (trigram), ST_DWithin (GiST), keyset theo index feed.
/// Sắp xếp, phân trang và đọc cột để EF làm.
/// </summary>
internal sealed class PostgresListingSearch(
    AppDbContext db,
    ListingCardFactory cards,
    IPromotedListingsProvider promoted) : IListingSearch
{
    private static readonly GeometryFactory Geo = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(4326);

    public async Task<CursorPage<ListingCard>> SearchAsync(ListingSearchQuery query, CancellationToken ct)
    {
        var where = new List<string> { "l.status = 'Active'" };
        var parameters = new List<NpgsqlParameter>();

        string P(object value, NpgsqlDbType? type = null)
        {
            var name = $"@p{parameters.Count}";
            parameters.Add(type is { } t ? new NpgsqlParameter(name, t) { Value = value } : new NpgsqlParameter(name, value));
            return name;
        }

        if (query.CategoryIds is { Count: > 0 } categoryIds)
        {
            where.Add($"l.category_id = ANY({P(categoryIds.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid)})");
        }

        if (query.ProvinceCode is { } province)
        {
            where.Add($"l.province_code = {P(province)}");
        }

        if (query.WardCode is { } ward)
        {
            where.Add($"l.ward_code = {P(ward)}");
        }

        if (query.PriceMin is { } min)
        {
            where.Add($"l.price >= {P(min)}");
        }

        if (query.PriceMax is { } max)
        {
            where.Add($"l.price <= {P(max)}");
        }

        if (query.WithPhotosOnly)
        {
            where.Add("l.image_count > 0");
        }

        if (query.SellerId is { } sellerId)
        {
            where.Add($"l.seller_id = {P(sellerId)}");
        }

        if (query.ExcludeListingId is { } excluded)
        {
            where.Add($"l.id <> {P(excluded)}");
        }

        // Từ khoá: mỗi từ (đã bỏ dấu) phải xuất hiện. "dam du tiec" khớp "Đầm đen dự tiệc".
        // Chịu lỗi gõ (similarity) sẽ thêm ở mốc 2.
        foreach (var token in VietnameseText.Normalize(query.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
        {
            var escaped = token.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            where.Add($"l.search_text ILIKE {P($"%{escaped}%")}");
        }

        // Thuộc tính chọn: OR các giá trị trong cùng thuộc tính, AND giữa các thuộc tính. Mỗi vế dùng được index GIN.
        foreach (var (code, values) in query.Selects)
        {
            var ors = values.Select(v =>
            {
                // Màu sắc là mảng: {"color":["black"]} @> vẫn khớp khi tin có nhiều màu.
                var json = code == "color"
                    ? JsonSerializer.Serialize(new Dictionary<string, string[]> { [code] = [v] })
                    : JsonSerializer.Serialize(new Dictionary<string, string> { [code] = v });
                return $"l.attributes @> {P(json, NpgsqlDbType.Jsonb)}";
            });
            where.Add($"({string.Join(" OR ", ors)})");
        }

        foreach (var (code, range) in query.Ranges)
        {
            var value = $"(CASE WHEN jsonb_typeof(l.attributes -> {P(code)}) = 'number' THEN (l.attributes ->> {P(code)})::numeric END)";
            if (range.Min is { } rmin)
            {
                where.Add($"{value} >= {P(rmin)}");
            }

            if (range.Max is { } rmax)
            {
                where.Add($"{value} <= {P(rmax)}");
            }
        }

        Point? origin = null;
        string? originSql = null;
        if (query.HasLocation)
        {
            origin = Geo.CreatePoint(new Coordinate(query.Longitude!.Value, query.Latitude!.Value));
            originSql = $"ST_SetSRID(ST_MakePoint({P(query.Longitude.Value)}, {P(query.Latitude.Value)}), 4326)::geography";
            if (query.RadiusKm is { } radius)
            {
                where.Add($"ST_DWithin(l.location, {originSql}, {P(radius * 1000d)})");
            }
        }

        // Keyset: chỉ lấy dòng "sau" dòng cuối trang trước, theo đúng thứ tự sắp xếp.
        var cursor = KeysetCursor.TryDecode(query.Cursor, query.Sort);
        if (cursor is not null && long.TryParse(cursor.Value.Split('|')[0], out var cursorSeq))
        {
            var cursorValue = cursor.Value.Split('|').ElementAtOrDefault(1) ?? string.Empty;
            switch (query.Sort)
            {
                case ListingSorts.PriceAsc when decimal.TryParse(cursorValue, CultureInfo.InvariantCulture, out var price):
                    where.Add($"(l.price, l.seq) > ({P(price)}, {P(cursorSeq)})");
                    break;
                case ListingSorts.PriceDesc when decimal.TryParse(cursorValue, CultureInfo.InvariantCulture, out var price):
                    where.Add($"(l.price, l.seq) < ({P(price)}, {P(cursorSeq)})");
                    break;
                case ListingSorts.Nearest when originSql is not null && double.TryParse(cursorValue, CultureInfo.InvariantCulture, out var distance):
                    where.Add($"(ST_Distance(l.location, {originSql}), l.seq) > ({P(distance)}, {P(cursorSeq)})");
                    break;
                case ListingSorts.Newest when DateTimeOffset.TryParse(cursorValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var bumped):
                    where.Add($"(l.bumped_at, l.seq) < ({P(bumped.ToUniversalTime(), NpgsqlDbType.TimestampTz)}, {P(cursorSeq)})");
                    break;
            }
        }

        var sql = $"SELECT * FROM listings.listings AS l WHERE {string.Join(" AND ", where)}";
        var filtered = db.Set<Listing>().FromSqlRaw(sql, parameters.Cast<object>().ToArray()).AsNoTracking();

        var ordered = query.Sort switch
        {
            ListingSorts.PriceAsc => filtered.OrderBy(l => l.Price).ThenBy(l => l.Seq),
            ListingSorts.PriceDesc => filtered.OrderByDescending(l => l.Price).ThenByDescending(l => l.Seq),
            ListingSorts.Nearest when origin is not null => filtered.OrderBy(l => l.Location.Distance(origin)).ThenBy(l => l.Seq),
            _ => filtered.OrderByDescending(l => l.BumpedAt).ThenByDescending(l => l.Seq),
        };

        var rows = await ordered
            .Take(query.Limit + 1)
            .Select(l => new ListingCardRow(
                l.Seq, l.Slug, l.Title, l.Price, l.IsNegotiable, l.Attributes, l.ProvinceCode, l.WardCode, l.BumpedAt,
                l.Images.OrderByDescending(i => i.IsCover).ThenBy(i => i.SortOrder).Select(i => i.StorageKey).FirstOrDefault(),
                l.Status,
                origin == null ? null : l.Location.Distance(origin),
                l.SellerId))
            .ToListAsync(ct);

        string? next = null;
        if (rows.Count > query.Limit)
        {
            rows.RemoveAt(rows.Count - 1);
            var last = rows[^1];
            var value = query.Sort switch
            {
                ListingSorts.PriceAsc or ListingSorts.PriceDesc => last.Price.ToString(CultureInfo.InvariantCulture),
                ListingSorts.Nearest => (last.DistanceMeters ?? 0).ToString("R", CultureInfo.InvariantCulture),
                _ => last.BumpedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            };
            next = new KeysetCursor(query.Sort, $"{last.Seq}|{value}").Encode();
        }

        var items = (await cards.BuildAsync(rows, ct)).ToList();

        // Trang 1: chèn tin quảng bá (giai đoạn 1 luôn rỗng). Không trùng với tin đã có trong trang.
        if (cursor is null)
        {
            var promotedSeqs = await promoted.GetPromotedAsync(query, 2, ct);
            var extra = promotedSeqs.Where(s => items.All(i => i.Seq != s)).ToList();
            if (extra.Count > 0)
            {
                items.InsertRange(0, await cards.LoadBySeqsAsync(db.Set<Listing>().Where(l => l.Status == ListingStatus.Active), extra, ct));
            }
        }

        return new CursorPage<ListingCard>(items, next);
    }
}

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
        if (query.Fuzzy)
        {
            return await FuzzySearchAsync(query, ct);
        }

        var f = Build(query);
        var where = f.Where;
        string P(object value, NpgsqlDbType? type = null) => f.Param(value, type);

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
                case ListingSorts.Nearest when f.OriginSql is not null && double.TryParse(cursorValue, CultureInfo.InvariantCulture, out var distance):
                    where.Add($"(ST_Distance(l.location, {f.OriginSql}), l.seq) > ({P(distance)}, {P(cursorSeq)})");
                    break;
                case ListingSorts.Newest when DateTimeOffset.TryParse(cursorValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var bumped):
                    where.Add($"(l.bumped_at, l.seq) < ({P(bumped.ToUniversalTime(), NpgsqlDbType.TimestampTz)}, {P(cursorSeq)})");
                    break;
            }
        }

        var sql = $"SELECT * FROM listings.listings AS l WHERE {string.Join(" AND ", where)}";
        var filtered = db.Set<Listing>().FromSqlRaw(sql, f.Parameters.Cast<object>().ToArray()).AsNoTracking();
        var origin = f.Origin;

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

    public async Task<int> CountAsync(ListingSearchQuery query, int cap, CancellationToken ct)
    {
        var f = Build(query);
        // Dừng đếm ở cap + 1 dòng: "1000+ tin" là đủ, không quét hết bảng cho bộ lọc rộng.
        var sql = $"""
            SELECT count(*)::int AS "Value"
            FROM (SELECT 1 FROM listings.listings AS l WHERE {string.Join(" AND ", f.Where)} LIMIT {cap + 1}) x
            """;
        return (await db.Database.SqlQueryRaw<int>(sql, f.Parameters.Cast<object>().ToArray()).ToListAsync(ct)).Single();
    }

    /// <summary>Tìm gần đúng: lọc như thường, từ khoá so bằng độ giống (pg_trgm word_similarity), giống nhất trước, 1 trang.</summary>
    private async Task<CursorPage<ListingCard>> FuzzySearchAsync(ListingSearchQuery query, CancellationToken ct)
    {
        var f = Build(query);
        var sql = $"""
            SELECT l.seq AS "Value"
            FROM listings.listings AS l
            WHERE {string.Join(" AND ", f.Where)}
            ORDER BY {f.SimilaritySql ?? "0"} DESC, l.bumped_at DESC, l.seq DESC
            LIMIT {query.Limit}
            """;
        var seqs = await db.Database.SqlQueryRaw<long>(sql, f.Parameters.Cast<object>().ToArray()).ToListAsync(ct);
        var items = await cards.LoadBySeqsAsync(db.Set<Listing>().Where(l => l.Status == ListingStatus.Active), seqs, ct);
        return new CursorPage<ListingCard>(items, null);
    }

    private sealed class Filter
    {
        public List<string> Where { get; } = ["l.status = 'Active'"];
        public List<NpgsqlParameter> Parameters { get; } = [];
        public Point? Origin { get; set; }
        public string? OriginSql { get; set; }
        public string? SimilaritySql { get; set; }

        public string Param(object value, NpgsqlDbType? type = null)
        {
            var name = $"@p{Parameters.Count}";
            Parameters.Add(type is { } t ? new NpgsqlParameter(name, t) { Value = value } : new NpgsqlParameter(name, value));
            return name;
        }
    }

    private static Filter Build(ListingSearchQuery query)
    {
        var f = new Filter();
        var where = f.Where;
        string P(object value, NpgsqlDbType? type = null) => f.Param(value, type);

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

        // Người bán đã xác thực SĐT (mục 3.2, 6.4). Đọc chéo schema users chỉ để lọc; khi chuyển tìm kiếm sang
        // Meilisearch thì cờ này nằm sẵn trong document của tin.
        if (query.VerifiedSellersOnly)
        {
            where.Add("EXISTS (SELECT 1 FROM users.users u WHERE u.id = l.seller_id AND u.phone_verified_at IS NOT NULL)");
        }

        if (query.DeliveryMask != 0)
        {
            where.Add($"(l.delivery & {P(query.DeliveryMask, NpgsqlDbType.Smallint)}) <> 0");
        }

        if (query.FreeShippingOnly)
        {
            where.Add($"l.shipping_fee = {P(nameof(ShippingFeePayer.Seller))}");
        }

        if (query.SellerId is { } sellerId)
        {
            where.Add($"l.seller_id = {P(sellerId)}");
        }

        if (query.ExcludeSellerId is { } excludedSeller)
        {
            where.Add($"l.seller_id <> {P(excludedSeller)}");
        }

        if (query.ExcludeListingId is { } excluded)
        {
            where.Add($"l.id <> {P(excluded)}");
        }

        if (query.PublishedAfter is { } after)
        {
            where.Add($"l.published_at > {P(after.ToUniversalTime(), NpgsqlDbType.TimestampTz)}");
        }

        var text = VietnameseText.Normalize(query.Text);
        if (query.Fuzzy && text.Length > 0)
        {
            // Lỗi gõ nhỏ (mục 3.3), xét từng từ khoá với từng chữ của tin (đã bỏ dấu). Một từ khoá "khớp" khi:
            // - từ ≤ 2 ký tự: trùng hẳn một chữ ("ao" không kéo theo "khoac", "cao");
            // - từ ≥ 3 ký tự: nằm trong một chữ, hoặc sai 1 ký tự (≥ 5 ký tự: 2), hoặc đảo chữ ("hao" → "hoa", "khaoc" → "khoac").
            // Tin phải khớp ít nhất một nửa số từ khoá; xếp theo số từ khớp rồi độ giống cả câu.
            // Không dùng được index (levenshtein theo từng chữ) nhưng chỉ chạy khi tìm đúng không ra tin, trên tin đang hiển thị;
            // khi dữ liệu lớn thì chuyển sang Meilisearch (đã chừa IListingSearch).
            var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(6).ToArray();
            var toks = P(tokens, NpgsqlDbType.Array | NpgsqlDbType.Text);
            var hits = $"""
                (SELECT count(*) FROM unnest({toks}) t WHERE EXISTS (
                    SELECT 1 FROM unnest(string_to_array(l.search_text, ' ')) w
                    WHERE w = t
                       OR (length(t) >= 3 AND (
                              strpos(w, t) > 0
                           OR levenshtein_less_equal(w, t, 2) <= CASE WHEN length(t) >= 5 THEN 2 ELSE 1 END
                           OR (length(w) = length(t) AND levenshtein_less_equal(w, t, 2) = 2
                               AND (SELECT string_agg(c, '' ORDER BY c) FROM regexp_split_to_table(w, '') c)
                                 = (SELECT string_agg(c, '' ORDER BY c) FROM regexp_split_to_table(t, '') c))))))
                """;
            where.Add($"{hits} * 2 >= {P(tokens.Length)}");
            f.SimilaritySql = $"{hits} DESC, word_similarity({P(text)}, l.search_text)";
        }
        else
        {
            // Từ khoá: mỗi từ (đã bỏ dấu) phải xuất hiện. "dam du tiec" khớp "Đầm đen dự tiệc".
            foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
            {
                var escaped = token.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                where.Add($"l.search_text ILIKE {P($"%{escaped}%")}");
            }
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

        if (query.HasLocation)
        {
            f.Origin = Geo.CreatePoint(new Coordinate(query.Longitude!.Value, query.Latitude!.Value));
            f.OriginSql = $"ST_SetSRID(ST_MakePoint({P(query.Longitude.Value)}, {P(query.Latitude.Value)}), 4326)::geography";
            if (query.RadiusKm is { } radius)
            {
                where.Add($"ST_DWithin(l.location, {f.OriginSql}, {P(radius * 1000d)})");
            }
        }

        return f;
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;

namespace TuXinh.Modules.Listings.Application;

/// <summary>
/// Đọc bộ lọc từ query string (bộ lọc nằm trên URL để chia sẻ được, mục 3.2):
/// <c>?q=dam&amp;category=dam-du-tiec&amp;province=ha-noi&amp;priceMin=100000&amp;a.size=M,L&amp;r.waist_cm=64-70&amp;lat=..&amp;lng=..&amp;radiusKm=5&amp;photos=1&amp;verified=1&amp;delivery=meetup,cod&amp;freeship=1&amp;sort=newest&amp;cursor=..</c>.
/// <c>fuzzy=1</c>: trang tìm gần đúng (API tự chuyển khi tìm đúng từ khoá không ra tin).
/// Chỉ nhận thuộc tính admin đánh dấu "dùng lọc" và giá trị có trong danh sách lựa chọn.
/// </summary>
internal sealed partial class ListingQueryParser(ICatalogReader catalog, ISellerDirectory sellers)
{
    public const int MaxLimit = 48;
    private const int MaxValuesPerAttribute = 10;
    private static readonly int[] AllowedRadiusKm = [2, 5, 10, 20];

    public async Task<(ListingSearchQuery? Query, Dictionary<string, string[]> Errors, CategoryDetail? Category)> ParseAsync(
        IQueryCollection qs, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();

        CategoryDetail? category = null;
        if (Str(qs, "category") is { } slug)
        {
            category = await catalog.GetCategoryAsync(slug, ct);
            if (category is null)
            {
                errors["category"] = ["Danh mục không tồn tại."];
            }
        }

        // Thuộc tính lọc được: theo danh mục nếu có, ngược lại mọi thuộc tính lọc được.
        var filterable = category is not null
            ? category.Attributes.Where(a => a.IsFilterable).ToDictionary(a => a.Code)
            : (await catalog.GetAttributeLookupAsync(ct)).Values.Where(a => a.IsFilterable).ToDictionary(a => a.Code);

        var selects = new Dictionary<string, IReadOnlyList<string>>();
        var ranges = new Dictionary<string, NumberRange>();
        foreach (var (key, value) in qs)
        {
            if (key.StartsWith("a.", StringComparison.Ordinal))
            {
                var code = key[2..];
                if (!filterable.TryGetValue(code, out var def) || def.DataType is not ("SingleSelect" or "MultiSelect"))
                {
                    errors[key] = ["Thuộc tính không dùng để lọc."];
                    continue;
                }

                var values = value.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct().Take(MaxValuesPerAttribute).ToList();
                var known = def.Options.Select(o => o.Value).ToHashSet();
                var valid = values.Where(v => known.Contains(v) || (def.AllowCustomValue && v.Length <= 60)).ToList();
                if (valid.Count > 0)
                {
                    selects[code] = valid;
                }
            }
            else if (key.StartsWith("r.", StringComparison.Ordinal))
            {
                var code = key[2..];
                if (!filterable.TryGetValue(code, out var def) || def.DataType != "Number")
                {
                    errors[key] = ["Thuộc tính không lọc theo khoảng được."];
                    continue;
                }

                var parts = value.ToString().Split('-', 2);
                var min = parts.Length > 0 ? Dec(parts[0]) : null;
                var max = parts.Length > 1 ? Dec(parts[1]) : null;
                if (min is not null || max is not null)
                {
                    ranges[code] = new NumberRange(min, max);
                }
            }
        }

        var priceMin = Dec(Str(qs, "priceMin"));
        var priceMax = Dec(Str(qs, "priceMax"));

        double? lat = Dbl(Str(qs, "lat")), lng = Dbl(Str(qs, "lng"));
        // Ngoài lãnh thổ Việt Nam (gần đúng) thì bỏ qua vị trí.
        if (lat is null || lng is null || lat is < 8 or > 24 || lng is < 102 or > 110)
        {
            lat = lng = null;
        }

        double? radius = null;
        if (Dbl(Str(qs, "radiusKm")) is { } r)
        {
            if (AllowedRadiusKm.Contains((int)r))
            {
                radius = r;
            }
            else
            {
                errors["radiusKm"] = ["Bán kính chỉ nhận 2, 5, 10 hoặc 20 km."];
            }
        }

        var sort = Str(qs, "sort") ?? ListingSorts.Newest;
        if (!ListingSorts.All.Contains(sort))
        {
            errors["sort"] = ["Kiểu sắp xếp không hợp lệ."];
        }
        else if (sort == ListingSorts.Nearest && lat is null)
        {
            sort = ListingSorts.Newest;
        }

        var limit = int.TryParse(Str(qs, "limit"), out var l) ? Math.Clamp(l, 1, MaxLimit) : 24;
        var text = Str(qs, "q");
        if (text is { Length: > 100 })
        {
            text = text[..100];
        }

        var province = Str(qs, "province");
        if (province is not null && !CodeRegex().IsMatch(province))
        {
            errors["province"] = ["Mã tỉnh không hợp lệ."];
        }

        var ward = Str(qs, "ward");
        if (ward is not null && !CodeRegex().IsMatch(ward))
        {
            errors["ward"] = ["Mã phường/xã không hợp lệ."];
        }

        // ?seller=username: tin của một người bán (trang /shop/{username}).
        Guid? sellerId = null;
        if (Str(qs, "seller") is { } seller)
        {
            sellerId = CodeRegex().IsMatch(seller) && await sellers.GetByUsernameAsync(seller, ct) is { } found ? found.Id : Guid.Empty;
        }

        // ?delivery=meetup,cod: tin nhận một trong các hình thức giao. ?freeship=1: người bán trả phí ship.
        short deliveryMask = 0;
        foreach (var code in (Str(qs, "delivery") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (DeliveryCodes.Methods.TryGetValue(code, out var method))
            {
                deliveryMask |= (short)method;
            }
            else
            {
                errors["delivery"] = ["Hình thức giao hàng không hợp lệ."];
            }
        }

        if (errors.Count > 0)
        {
            return (null, errors, category);
        }

        return (new ListingSearchQuery
        {
            Text = text,
            CategoryIds = category?.SelfAndDescendantIds,
            ProvinceCode = province,
            WardCode = ward,
            PriceMin = priceMin,
            PriceMax = priceMax,
            Selects = selects,
            Ranges = ranges,
            Latitude = lat,
            Longitude = lng,
            RadiusKm = radius,
            WithPhotosOnly = Str(qs, "photos") is "1" or "true",
            VerifiedSellersOnly = Str(qs, "verified") is "1" or "true",
            DeliveryMask = deliveryMask,
            FreeShippingOnly = Str(qs, "freeship") is "1" or "true",
            Fuzzy = text is not null && Str(qs, "fuzzy") is "1",
            SellerId = sellerId,
            Sort = sort,
            Cursor = Str(qs, "cursor"),
            Limit = limit,
        }, errors, category);
    }

    private static string? Str(IQueryCollection qs, string key) =>
        qs.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString().Trim() : null;

    private static decimal? Dec(string? s) =>
        decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d is >= 0 and <= 1_000_000_000 ? d : null;

    private static double? Dbl(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;

    [GeneratedRegex("^[a-z0-9-]{1,80}$")]
    private static partial Regex CodeRegex();
}

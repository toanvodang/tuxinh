using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.SharedKernel.Storage;

namespace TuXinh.Modules.Listings.Application;

/// <summary>Dòng thô đọc từ DB trước khi gắn nhãn (tên tỉnh, "Như mới"...).</summary>
internal sealed record ListingCardRow(
    long Seq, string Slug, string Title, decimal Price, bool IsNegotiable, string Attributes,
    string ProvinceCode, string? WardCode, DateTimeOffset BumpedAt, string? CoverKey, ListingStatus Status, double? DistanceMeters, Guid SellerId);

internal sealed class ListingCardFactory(ICatalogReader catalog, IOptions<StorageOptions> storage)
{
    public static IQueryable<ListingCardRow> Project(IQueryable<Listing> query) =>
        query.Select(l => new ListingCardRow(
            l.Seq, l.Slug, l.Title, l.Price, l.IsNegotiable, l.Attributes, l.ProvinceCode, l.WardCode, l.BumpedAt,
            l.Images.OrderByDescending(i => i.IsCover).ThenBy(i => i.SortOrder).Select(i => i.StorageKey).FirstOrDefault(),
            l.Status, null, l.SellerId));

    /// <summary>Đọc thẻ tin theo danh sách Seq, giữ nguyên thứ tự truyền vào (dùng cho HOT, ghim, tin quảng bá).</summary>
    public async Task<IReadOnlyList<ListingCard>> LoadBySeqsAsync(IQueryable<Listing> listings, IReadOnlyList<long> seqs, CancellationToken ct)
    {
        if (seqs.Count == 0)
        {
            return [];
        }

        var rows = await Project(listings.AsNoTracking().Where(l => seqs.Contains(l.Seq))).ToListAsync(ct);
        var order = seqs.Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i);
        return await BuildAsync(rows.OrderBy(r => order[r.Seq]).ToList(), ct);
    }

    public async Task<IReadOnlyList<ListingCard>> BuildAsync(IReadOnlyList<ListingCardRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var provinces = (await catalog.GetProvincesAsync(ct)).ToDictionary(p => p.Code);
        var wards = await catalog.GetWardsByCodesAsync(rows.Where(r => r.WardCode != null).Select(r => r.WardCode!).Distinct().ToList(), ct);
        var attributes = await catalog.GetAttributeLookupAsync(ct);

        return rows.Select(r =>
        {
            var (size, conditionCode) = ReadCardAttributes(r.Attributes);
            var sizeLabel = size is null ? null
                : attributes.TryGetValue(size.Value.Code, out var sizeDef) ? sizeDef.LabelOf(size.Value.Value) : size.Value.Value;
            var conditionLabel = conditionCode is not null && attributes.TryGetValue("condition", out var condDef)
                ? condDef.LabelOf(conditionCode) : null;

            return new ListingCard(
                r.Seq, r.Slug, r.Title, r.Price, r.IsNegotiable, sizeLabel, conditionLabel, conditionCode,
                provinces.TryGetValue(r.ProvinceCode, out var p) ? p.ShortName : r.ProvinceCode,
                r.WardCode is not null && wards.TryGetValue(r.WardCode, out var w) ? w.Name : null,
                RoundDistance(r.DistanceMeters),
                r.BumpedAt,
                r.CoverKey is null ? null : ImageUrl(r.CoverKey, "md"),
                r.Status.ToString(),
                r.SellerId);
        }).ToList();
    }

    public string ImageUrl(string storageKey, string size) =>
        $"{storage.Value.PublicBaseUrl.TrimEnd('/')}/{storageKey}_{size}.webp";

    /// <summary>Làm tròn khoảng cách để không lộ vị trí: dưới 1 km → 1; dưới 10 km → 0,5 km; còn lại → km chẵn.</summary>
    internal static double? RoundDistance(double? meters)
    {
        if (meters is null)
        {
            return null;
        }

        var km = meters.Value / 1000d;
        return km switch
        {
            < 1 => 1,
            < 10 => Math.Round(km * 2, MidpointRounding.AwayFromZero) / 2,
            _ => Math.Round(km),
        };
    }

    private static ((string Code, string Value)? Size, string? Condition) ReadCardAttributes(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            (string, string)? size = null;
            foreach (var code in new[] { "size", "shoe_size" })
            {
                if (root.TryGetProperty(code, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    size = (code, v.GetString()!);
                    break;
                }
            }

            var condition = root.TryGetProperty("condition", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            return (size, condition);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}

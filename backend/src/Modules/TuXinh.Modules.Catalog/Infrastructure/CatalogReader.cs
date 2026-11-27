using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Catalog.Domain;
using TuXinh.Persistence;

namespace TuXinh.Modules.Catalog.Infrastructure;

/// <summary>
/// Danh mục + thuộc tính ít dòng (vài trăm) nên nạp nguyên bản chụp vào cache rồi tính trong bộ nhớ.
/// HybridCache: tầng 1 là RAM; khi chạy nhiều server chỉ cần đăng ký Redis làm tầng 2, không sửa code này.
/// Admin sửa danh mục thì gọi <c>RemoveByTagAsync(CatalogReader.CacheTag)</c>.
/// </summary>
internal sealed class CatalogReader(AppDbContext db, HybridCache cache) : ICatalogReader
{
    public const string CacheTag = "catalog";

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(30),
        LocalCacheExpiration = TimeSpan.FromMinutes(10),
    };

    private static readonly string[] Tags = [CacheTag];

    public async Task<IReadOnlyList<CategoryTreeNode>> GetCategoryTreeAsync(CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(ct);
        return BuildChildren(snapshot, null);

        static List<CategoryTreeNode> BuildChildren(CatalogSnapshot s, Guid? parentId) =>
            s.Categories.Where(c => c.ParentId == parentId)
                .OrderBy(c => c.SortOrder)
                .Select(c => new CategoryTreeNode(c.Name, c.Slug, c.IsFeatured, BuildChildren(s, c.Id)))
                .ToList();
    }

    public async Task<CategoryDetail?> GetCategoryAsync(string slug, CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(ct);
        var category = snapshot.Categories.FirstOrDefault(c => c.Slug == slug);
        return category is null ? null : BuildDetail(snapshot, category);
    }

    public async Task<CategoryDetail?> GetCategoryAsync(Guid id, CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(ct);
        var category = snapshot.Categories.FirstOrDefault(c => c.Id == id);
        return category is null ? null : BuildDetail(snapshot, category);
    }

    public async Task<IReadOnlyList<ProvinceDto>> GetProvincesAsync(CancellationToken ct) =>
        await cache.GetOrCreateAsync(
            "catalog:provinces",
            async token => await db.Set<Province>().AsNoTracking()
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
                .Select(p => new ProvinceDto(p.Code, p.Name, p.ShortName ?? p.Name, p.Slug))
                .ToListAsync(token),
            CacheOptions, Tags, ct);

    public async Task<IReadOnlyList<WardDto>> GetWardsAsync(string provinceCode, CancellationToken ct) =>
        await cache.GetOrCreateAsync(
            $"catalog:wards:{provinceCode}",
            async token => (await db.Set<Ward>().AsNoTracking()
                    .Where(w => w.ProvinceCode == provinceCode)
                    .OrderBy(w => w.Name)
                    .ToListAsync(token))
                .Select(ToDto)
                .ToList(),
            CacheOptions, Tags, ct);

    public async Task<WardDto?> GetWardAsync(string wardCode, CancellationToken ct)
    {
        var ward = await db.Set<Ward>().AsNoTracking().FirstOrDefaultAsync(w => w.Code == wardCode, ct);
        return ward is null ? null : ToDto(ward);
    }

    public async Task<IReadOnlyDictionary<string, WardDto>> GetWardsByCodesAsync(IReadOnlyCollection<string> wardCodes, CancellationToken ct)
    {
        if (wardCodes.Count == 0)
        {
            return new Dictionary<string, WardDto>();
        }

        var wards = await db.Set<Ward>().AsNoTracking().Where(w => wardCodes.Contains(w.Code)).ToListAsync(ct);
        return wards.ToDictionary(w => w.Code, ToDto);
    }

    // Đọc nguyên điểm rồi tách toạ độ trong C#: ST_X/ST_Y của PostGIS chỉ nhận geometry, cột ở đây là geography.
    private static WardDto ToDto(Ward w) => new(w.Code, w.ProvinceCode, w.Name, w.Slug, w.Center.Y, w.Center.X);

    public async Task<IReadOnlyDictionary<string, AttributeDto>> GetAttributeLookupAsync(CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(ct);
        return snapshot.Attributes
            .GroupBy(a => a.Attribute.Code)
            .ToDictionary(g => g.Key, g => g.First().Attribute);
    }

    private async Task<CatalogSnapshot> GetSnapshotAsync(CancellationToken ct) =>
        await cache.GetOrCreateAsync("catalog:snapshot", LoadSnapshotAsync, CacheOptions, Tags, ct);

    private async ValueTask<CatalogSnapshot> LoadSnapshotAsync(CancellationToken ct)
    {
        var categories = await db.Set<Category>().AsNoTracking()
            .Where(c => c.IsActive)
            .Select(c => new CategoryDto(c.Id, c.Name, c.Slug, c.ParentId, c.Level, c.SortOrder, c.IsFeatured))
            .ToListAsync(ct);

        var definitions = await db.Set<AttributeDefinition>().AsNoTracking().ToListAsync(ct);
        var links = await db.Set<CategoryAttribute>().AsNoTracking().ToListAsync(ct);

        var byId = definitions.ToDictionary(d => d.Id);
        var categoryAttributes = links
            .Where(l => byId.ContainsKey(l.AttributeId))
            .Select(l =>
            {
                var d = byId[l.AttributeId];
                return new CategoryAttributeLink(l.CategoryId, new AttributeDto(
                    d.Code, d.Name, d.DataType.ToString(), d.Unit, d.Group, d.AllowCustomValue,
                    l.IsRequired, l.IsFilterable, l.SortOrder,
                    d.Options.Select(o => new AttributeOptionDto(o.Value, o.Label)).ToList()));
            })
            .ToList();

        return new CatalogSnapshot(categories, categoryAttributes);
    }

    private static CategoryDetail BuildDetail(CatalogSnapshot s, CategoryDto category)
    {
        var breadcrumb = new List<CategoryDto>();
        for (var current = category; current is not null;
             current = current.ParentId is { } pid ? s.Categories.FirstOrDefault(c => c.Id == pid) : null)
        {
            breadcrumb.Insert(0, current);
        }

        // Thuộc tính kế thừa từ danh mục cha: gắn "Size" vào "Đầm" thì "Đầm dự tiệc" cũng có.
        // Danh mục con khai báo lại cùng mã thì ghi đè (vd: bắt buộc/không).
        var attributes = new Dictionary<string, AttributeDto>();
        foreach (var node in breadcrumb)
        {
            foreach (var link in s.Attributes.Where(a => a.CategoryId == node.Id))
            {
                attributes[link.Attribute.Code] = link.Attribute;
            }
        }

        var ids = new List<Guid>();
        Collect(category.Id);

        return new CategoryDetail(
            category,
            breadcrumb,
            s.Categories.Where(c => c.ParentId == category.Id).OrderBy(c => c.SortOrder).ToList(),
            attributes.Values.OrderBy(a => a.SortOrder).ToList(),
            ids);

        void Collect(Guid id)
        {
            ids.Add(id);
            foreach (var child in s.Categories.Where(c => c.ParentId == id))
            {
                Collect(child.Id);
            }
        }
    }

    internal sealed record CategoryAttributeLink(Guid CategoryId, AttributeDto Attribute);

    internal sealed record CatalogSnapshot(List<CategoryDto> Categories, List<CategoryAttributeLink> Attributes);
}

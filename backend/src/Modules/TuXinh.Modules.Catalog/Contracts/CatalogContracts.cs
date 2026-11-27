namespace TuXinh.Modules.Catalog.Contracts;

// Kiểu công khai của module Catalog. Module khác chỉ dùng những kiểu trong namespace Contracts này,
// không đụng vào entity/DbSet của Catalog.

public sealed record CategoryDto(Guid Id, string Name, string Slug, Guid? ParentId, short Level, int SortOrder, bool IsFeatured);

public sealed record CategoryTreeNode(string Name, string Slug, bool IsFeatured, IReadOnlyList<CategoryTreeNode> Children);

public sealed record AttributeOptionDto(string Value, string Label);

public sealed record AttributeDto(
    string Code,
    string Name,
    string DataType,
    string? Unit,
    string? Group,
    bool AllowCustomValue,
    bool IsRequired,
    bool IsFilterable,
    int SortOrder,
    IReadOnlyList<AttributeOptionDto> Options)
{
    public string? LabelOf(string? value) =>
        value is null ? null : Options.FirstOrDefault(o => o.Value == value)?.Label ?? value;
}

public sealed record CategoryDetail(
    CategoryDto Category,
    IReadOnlyList<CategoryDto> Breadcrumb,
    IReadOnlyList<CategoryDto> Children,
    IReadOnlyList<AttributeDto> Attributes,
    IReadOnlyList<Guid> SelfAndDescendantIds);

public sealed record ProvinceDto(string Code, string Name, string ShortName, string Slug);

public sealed record WardDto(string Code, string ProvinceCode, string Name, string Slug, double Latitude, double Longitude);

public interface ICatalogReader
{
    Task<IReadOnlyList<CategoryTreeNode>> GetCategoryTreeAsync(CancellationToken ct);

    Task<CategoryDetail?> GetCategoryAsync(string slug, CancellationToken ct);

    Task<CategoryDetail?> GetCategoryAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<ProvinceDto>> GetProvincesAsync(CancellationToken ct);

    Task<IReadOnlyList<WardDto>> GetWardsAsync(string provinceCode, CancellationToken ct);

    Task<WardDto?> GetWardAsync(string wardCode, CancellationToken ct);

    Task<IReadOnlyDictionary<string, WardDto>> GetWardsByCodesAsync(IReadOnlyCollection<string> wardCodes, CancellationToken ct);

    /// <summary>Mọi định nghĩa thuộc tính theo mã (để gắn nhãn "like_new" → "Như mới" trên thẻ tin).</summary>
    Task<IReadOnlyDictionary<string, AttributeDto>> GetAttributeLookupAsync(CancellationToken ct);
}

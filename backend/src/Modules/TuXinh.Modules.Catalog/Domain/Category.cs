using TuXinh.SharedKernel.Domain;

namespace TuXinh.Modules.Catalog.Domain;

/// <summary>Danh mục tối đa 3 cấp trong DB; giao diện giai đoạn 1 dùng 2 cấp (Đầm → Đầm dự tiệc).</summary>
public sealed class Category : Entity
{
    public const int MaxLevel = 3;

    private Category() { }

    public Category(string name, string slug, Category? parent, int sortOrder)
    {
        if (parent is not null && parent.Level >= MaxLevel)
        {
            throw new InvalidOperationException($"Danh mục tối đa {MaxLevel} cấp.");
        }

        Name = name;
        Slug = slug;
        ParentId = parent?.Id;
        Level = (short)((parent?.Level ?? 0) + 1);
        SortOrder = sortOrder;
        IsActive = true;
    }

    public Guid? ParentId { get; private set; }
    public string Name { get; private set; } = string.Empty;

    /// <summary>Duy nhất toàn hệ thống, dùng trong URL: /c/dam/dam-du-tiec.</summary>
    public string Slug { get; private set; } = string.Empty;

    public short Level { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsFeatured { get; set; }

    /// <summary>Sửa trong trang quản trị. Slug không đổi: URL danh mục đã được Google lập chỉ mục.</summary>
    public void Edit(string name, int sortOrder, bool isActive, bool isFeatured)
    {
        Name = name;
        SortOrder = sortOrder;
        IsActive = isActive;
        IsFeatured = isFeatured;
    }
}

public enum AttributeDataType
{
    SingleSelect = 1,
    MultiSelect = 2,
    Number = 3,
    Text = 4,
}

public sealed record AttributeOption(string Value, string Label);

/// <summary>Định nghĩa thuộc tính (Size, Tình trạng, Số đo...). Admin cấu hình; gắn vào danh mục qua <see cref="CategoryAttribute"/>.</summary>
public sealed class AttributeDefinition : Entity
{
    private AttributeDefinition() { }

    public AttributeDefinition(string code, string name, AttributeDataType dataType, int sortOrder, string? unit = null, string? group = null, bool allowCustomValue = false)
    {
        Code = code;
        Name = name;
        DataType = dataType;
        SortOrder = sortOrder;
        Unit = unit;
        Group = group;
        AllowCustomValue = allowCustomValue;
    }

    /// <summary>Khoá trong JSONB của tin đăng: attributes->>'size'.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;
    public AttributeDataType DataType { get; private set; }
    public string? Unit { get; private set; }

    /// <summary>Gom nhóm khi hiển thị, vd "measurements" cho Dài/Ngực/Eo/Mông.</summary>
    public string? Group { get; private set; }

    /// <summary>Chọn 1 + nhập mới (Thương hiệu).</summary>
    public bool AllowCustomValue { get; private set; }

    public int SortOrder { get; private set; }
    public List<AttributeOption> Options { get; private set; } = [];

    /// <summary>Mã (khoá JSONB trên tin) và kiểu dữ liệu không đổi được: tin cũ đang lưu theo mã này.</summary>
    public void Edit(string name, string? unit, string? group, bool allowCustomValue, int sortOrder, IEnumerable<AttributeOption> options)
    {
        Name = name;
        Unit = unit;
        Group = group;
        AllowCustomValue = allowCustomValue;
        SortOrder = sortOrder;
        Options = options.ToList();
    }
}

/// <summary>Thuộc tính áp dụng cho một danh mục và mọi danh mục con của nó.</summary>
public sealed class CategoryAttribute
{
    private CategoryAttribute() { }

    public CategoryAttribute(Guid categoryId, Guid attributeId, bool isRequired, bool isFilterable, int sortOrder)
    {
        CategoryId = categoryId;
        AttributeId = attributeId;
        IsRequired = isRequired;
        IsFilterable = isFilterable;
        SortOrder = sortOrder;
    }

    public Guid CategoryId { get; private set; }
    public Guid AttributeId { get; private set; }
    public bool IsRequired { get; private set; }
    public bool IsFilterable { get; private set; }
    public int SortOrder { get; private set; }
}

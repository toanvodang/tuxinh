using NetTopologySuite.Geometries;

namespace TuXinh.Modules.Catalog.Domain;

/// <summary>Tỉnh/thành theo mô hình 2 cấp (34 tỉnh/thành). Lưu trong bảng, admin sửa được, không hard-code.</summary>
public sealed class Province
{
    private Province() { }

    public Province(string code, string name, string slug, int sortOrder)
    {
        Code = code;
        Name = name;
        Slug = slug;
        SortOrder = sortOrder;
    }

    /// <summary>Khoá nội bộ ổn định (dạng slug: "ha-noi"). Không đổi kể cả khi tên đổi.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>Mã hành chính chính thức; điền khi nhập file phường/xã chính thức để ghép đúng.</summary>
    public string? OfficialCode { get; set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Tâm hành chính gần đúng: dùng khi tin không chọn phường/xã.</summary>
    public Point? Center { get; set; }

    /// <summary>Tên ngắn để hiển thị trên thẻ tin: "TP.HCM", "Hà Nội".</summary>
    public string? ShortName { get; set; }

    public string Slug { get; private set; } = string.Empty;
    public int SortOrder { get; private set; }

    public void Rename(string name, string? shortName)
    {
        Name = name;
        ShortName = shortName;
    }
}

/// <summary>
/// Phường/xã. <see cref="Center"/> là toạ độ trung tâm: tin đăng chỉ dùng toạ độ này,
/// không bao giờ lưu vị trí thật của người bán (mục 3.4).
/// </summary>
public sealed class Ward
{
    private Ward() { }

    public Ward(string code, string provinceCode, string name, string slug, Point center)
    {
        Code = code;
        ProvinceCode = provinceCode;
        Name = name;
        Slug = slug;
        Center = center;
    }

    public string Code { get; private set; } = string.Empty;

    /// <summary>Mã phường/xã chính thức (khi nhập từ file chính thức).</summary>
    public string? OfficialCode { get; set; }

    public string ProvinceCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public Point Center { get; private set; } = null!;

    /// <summary>Quản trị đã sửa tay tên / toạ độ: lần đồng bộ file chính thức sau không ghi đè.</summary>
    public bool ManualOverride { get; private set; }

    public void EditByAdmin(string name, double latitude, double longitude)
    {
        Name = name;
        Center = new Point(longitude, latitude) { SRID = 4326 };
        ManualOverride = true;
    }

    /// <summary>Cập nhật theo file chính thức (đổi tên, xã lên phường, chỉnh toạ độ). Trả true nếu có thay đổi. Slug giữ nguyên.</summary>
    public bool SyncOfficial(string name, double latitude, double longitude)
    {
        if (ManualOverride)
        {
            return false;
        }

        var moved = Math.Abs(Center.Y - latitude) > 1e-6 || Math.Abs(Center.X - longitude) > 1e-6;
        if (Name == name && !moved)
        {
            return false;
        }

        Name = name;
        if (moved)
        {
            Center = new Point(longitude, latitude) { SRID = 4326 };
        }

        return true;
    }
}

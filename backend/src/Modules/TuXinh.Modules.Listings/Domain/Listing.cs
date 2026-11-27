using NetTopologySuite.Geometries;
using TuXinh.SharedKernel.Domain;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Listings.Domain;

public enum ListingStatus
{
    Draft = 1,
    Pending = 2,
    Active = 3,
    Sold = 4,
    Hidden = 5,
    Expired = 6,
    Rejected = 7,
    Removed = 8,
}

/// <summary>Tin đăng. Trạng thái: Nháp → Chờ duyệt → Đang hiển thị → Đã bán / Đã ẩn / Hết hạn / Bị từ chối / Bị gỡ.</summary>
public sealed class Listing : Entity
{
    private readonly List<ListingImage> _images = [];

    private Listing() { }

    public Listing(Guid sellerId, Guid categoryId, string title, string description, decimal price, bool isNegotiable,
        string attributesJson, string provinceCode, string? wardCode, Point location, DateTimeOffset now)
    {
        SellerId = sellerId;
        CategoryId = categoryId;
        ProvinceCode = provinceCode;
        WardCode = wardCode;
        Location = location;
        CreatedAt = now;
        UpdatedAt = now;
        BumpedAt = now;
        Status = ListingStatus.Draft;
        Update(title, description, price, isNegotiable, attributesJson, now);
    }

    /// <summary>Số thứ tự tăng dần: dùng trong URL (/tin/dam-den-du-tiec-12345) và làm khoá phụ cho phân trang keyset.</summary>
    public long Seq { get; private set; }

    public Guid SellerId { get; private set; }
    public Guid CategoryId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;

    /// <summary>Chữ thuần, không HTML (mục 4.1).</summary>
    public string Description { get; private set; } = string.Empty;

    /// <summary>VND, kiểu numeric (mục 10: chuẩn bị cho thanh toán).</summary>
    public decimal Price { get; private set; }

    public bool IsNegotiable { get; private set; }

    /// <summary>Giá sỉ: DB hỗ trợ, giao diện giai đoạn 1 ẩn mặc định.</summary>
    public decimal? WholesalePrice { get; set; }

    /// <summary>Thuộc tính động theo danh mục, JSONB có index GIN: {"size":"M","condition":"like_new","waist_cm":68,...}.</summary>
    public string Attributes { get; private set; } = "{}";

    public string ProvinceCode { get; private set; } = string.Empty;
    public string? WardCode { get; private set; }

    /// <summary>Toạ độ TÂM phường/xã (hoặc tỉnh), không bao giờ là vị trí thật của người bán (mục 3.4).</summary>
    public Point Location { get; private set; } = null!;

    /// <summary>Tiêu đề + thương hiệu đã bỏ dấu, chữ thường: tìm có dấu/không dấu đều ra (index trigram).</summary>
    public string SearchText { get; private set; } = string.Empty;

    public string? YoutubeId { get; set; }
    public ListingStatus Status { get; private set; }
    public string? StatusReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>Thời điểm "Làm mới" gần nhất; danh sách mặc định sắp theo cột này (mục 4.3, 5.2).</summary>
    public DateTimeOffset BumpedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }
    public DateTimeOffset? SoldAt { get; private set; }

    public int ImageCount { get; private set; }
    public int ViewCount { get; private set; }
    public int FavoriteCount { get; private set; }
    public int ContactCount { get; private set; }

    public IReadOnlyList<ListingImage> Images => _images;

    public void Update(string title, string description, decimal price, bool isNegotiable, string attributesJson, DateTimeOffset now)
    {
        Title = title.Trim();
        Slug = VietnameseText.Slugify(Title);
        Description = description.Trim();
        Price = price;
        IsNegotiable = isNegotiable;
        Attributes = attributesJson;
        UpdatedAt = now;
        RefreshSearchText();
    }

    public void AddImage(string storageKey, int width, int height, bool isCover)
    {
        _images.Add(new ListingImage(Id, storageKey, width, height, (short)_images.Count, isCover));
        ImageCount = _images.Count;
    }

    public void Publish(DateTimeOffset now, int expireDays)
    {
        if (Status is not (ListingStatus.Draft or ListingStatus.Pending or ListingStatus.Expired or ListingStatus.Hidden))
        {
            throw new InvalidOperationException($"Không thể hiển thị tin ở trạng thái {Status}.");
        }

        Status = ListingStatus.Active;
        PublishedAt ??= now;
        BumpedAt = now;
        ExpiresAt = now.AddDays(expireDays);
        UpdatedAt = now;
        Raise(new ListingPublished(Id, SellerId, CategoryId, now));
    }

    public void MarkSold(DateTimeOffset now)
    {
        if (Status != ListingStatus.Active)
        {
            throw new InvalidOperationException("Chỉ tin đang hiển thị mới đánh dấu đã bán được.");
        }

        Status = ListingStatus.Sold;
        SoldAt = now;
        UpdatedAt = now;
        // Sự kiện "tin đã bán" qua outbox: thông báo người đã yêu thích, sau này module Orders cắm vào (mục 10).
        Raise(new ListingSold(Id, SellerId, now));
    }

    /// <summary>Chỉ dùng cho dữ liệu mẫu: đặt lùi thời điểm làm mới.</summary>
    internal void SetBumpedAtForSeed(DateTimeOffset at) => BumpedAt = at;

    private void RefreshSearchText()
    {
        string? brand = null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(Attributes);
            if (doc.RootElement.TryGetProperty("brand", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                brand = b.GetString();
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Thuộc tính đã được kiểm tra ở tầng API; ở đây chỉ bỏ qua thương hiệu nếu JSON lỗi.
        }

        SearchText = VietnameseText.Normalize($"{Title} {brand?.Replace('-', ' ')}");
    }
}

public sealed class ListingImage
{
    private ListingImage() { }

    internal ListingImage(Guid listingId, string storageKey, int width, int height, short sortOrder, bool isCover)
    {
        ListingId = listingId;
        StorageKey = storageKey;
        Width = width;
        Height = height;
        SortOrder = sortOrder;
        IsCover = isCover;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid ListingId { get; private set; }

    /// <summary>Tiền tố trên R2; 3 biến thể: {key}_sm.webp (~300px), _md.webp (~800px), _lg.webp (~1200px).</summary>
    public string StorageKey { get; private set; } = string.Empty;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public short SortOrder { get; private set; }
    public bool IsCover { get; private set; }
}

public sealed record ListingPublished(Guid ListingId, Guid SellerId, Guid CategoryId, DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record ListingSold(Guid ListingId, Guid SellerId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// Hoạt động theo giờ của mỗi tin: tính "HOT hôm nay" đúng theo 24 giờ qua (mục 5.1)
/// và làm số liệu thống kê cho người bán / dashboard.
/// </summary>
public sealed class ListingActivityHourly
{
    public Guid ListingId { get; set; }
    public DateTimeOffset HourStart { get; set; }
    public int Views { get; set; }
    public int Favorites { get; set; }
    public int Contacts { get; set; }
}

/// <summary>Tin biên tập viên ghim tay vào khối "HOT hôm nay".</summary>
public sealed class HomePin
{
    public Guid ListingId { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset PinnedUntil { get; set; }
    public Guid PinnedBy { get; set; }
}

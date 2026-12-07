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

    /// <summary>Người bán xoá (xoá mềm): không hiển thị ở đâu, chỉ admin xem trong lịch sử (mục 4.6).</summary>
    Deleted = 9,

    /// <summary>
    /// Tạm ẩn chờ xử lý (mục 4.7, 7.2): đủ số người báo cáo, hoặc tài khoản người bán đang bị khoá.
    /// Lý do nằm ở <see cref="Listing.HoldReason"/>; xử lý xong thì hiện lại hoặc gỡ.
    /// </summary>
    Suspended = 10,
}

public static class HoldReasons
{
    public const string Reports = "reports";
    public const string SellerLocked = "seller_locked";
}

/// <summary>Hình thức giao hàng người bán nhận (chọn nhiều). Lưu dạng bit để lọc "một trong các hình thức" bằng một phép AND.</summary>
[Flags]
public enum DeliveryMethods : short
{
    /// <summary>Tin đăng trước khi có trường này: chưa khai báo, không hiện và không khớp bộ lọc.</summary>
    None = 0,
    Meetup = 1,
    Cod = 2,
    Prepaid = 4,
}

/// <summary>Ai trả phí ship. Chỉ có khi tin nhận giao qua đơn vị vận chuyển (COD / chuyển khoản trước).</summary>
public enum ShippingFeePayer
{
    Buyer = 1,
    Seller = 2,
    Negotiable = 3,
}

/// <summary>Mã dùng ở API / URL: meetup, cod, prepaid; buyer, seller, negotiable.</summary>
public static class DeliveryCodes
{
    public static readonly IReadOnlyDictionary<string, DeliveryMethods> Methods = new Dictionary<string, DeliveryMethods>
    {
        ["meetup"] = DeliveryMethods.Meetup,
        ["cod"] = DeliveryMethods.Cod,
        ["prepaid"] = DeliveryMethods.Prepaid,
    };

    public static readonly IReadOnlyDictionary<string, ShippingFeePayer> FeePayers = new Dictionary<string, ShippingFeePayer>
    {
        ["buyer"] = ShippingFeePayer.Buyer,
        ["seller"] = ShippingFeePayer.Seller,
        ["negotiable"] = ShippingFeePayer.Negotiable,
    };

    public static IReadOnlyList<string> ToCodes(DeliveryMethods methods) =>
        Methods.Where(m => methods.HasFlag(m.Value)).Select(m => m.Key).ToList();

    public static string? ToCode(ShippingFeePayer? payer) =>
        payer is { } p ? FeePayers.First(f => f.Value == p).Key : null;

    /// <summary>Có giao qua đơn vị vận chuyển (mới cần biết ai trả phí ship).</summary>
    public static bool Ships(DeliveryMethods methods) => (methods & (DeliveryMethods.Cod | DeliveryMethods.Prepaid)) != 0;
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

    /// <summary>Hình thức giao hàng (gặp trực tiếp / ship COD / ship chuyển khoản trước). None: tin cũ chưa khai báo.</summary>
    public DeliveryMethods Delivery { get; private set; }

    /// <summary>Ai trả phí ship; null khi chỉ gặp trực tiếp hoặc tin cũ chưa khai báo.</summary>
    public ShippingFeePayer? ShippingFee { get; private set; }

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

    /// <summary>Vì sao tin đang <see cref="ListingStatus.Suspended"/> (<see cref="HoldReasons"/>).</summary>
    public string? HoldReason { get; private set; }

    /// <summary>
    /// Lý do tin phải duyệt tay (mục 7.3): "manual", "keyword:…", "new_account", "contact_info", "abnormal_price", "reported_account".
    /// Hiện trong hàng chờ duyệt để kiểm duyệt viên biết cần soi chỗ nào.
    /// </summary>
    public List<string> ReviewFlags { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>Thời điểm "Làm mới" gần nhất; danh sách mặc định sắp theo cột này (mục 4.3, 5.2).</summary>
    public DateTimeOffset BumpedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    /// <summary>Đã nhắc người bán "tin sắp hết hạn" cho kỳ hiển thị hiện tại (mục 6.5). Gia hạn / đăng lại thì xoá.</summary>
    public DateTimeOffset? ExpiryRemindedAt { get; private set; }
    public DateTimeOffset? SoldAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    public int ImageCount { get; private set; }
    public int ViewCount { get; private set; }
    public int FavoriteCount { get; private set; }
    public int ContactCount { get; private set; }

    public IReadOnlyList<ListingImage> Images => _images;

    public void Update(string title, string description, decimal price, bool isNegotiable, string attributesJson, DateTimeOffset now)
    {
        // Tin đang hiển thị hạ giá → báo người đã lưu tin (mục 6.5). Handler kiểm lại trạng thái lúc xử lý.
        if (Status == ListingStatus.Active && price < Price)
        {
            Raise(new ListingPriceDropped(Id, SellerId, Price, price, now));
        }

        Title = title.Trim();
        Slug = VietnameseText.Slugify(Title);
        Description = description.Trim();
        Price = price;
        IsNegotiable = isNegotiable;
        Attributes = attributesJson;
        UpdatedAt = now;
        RefreshSearchText();
    }

    public void SetDelivery(DeliveryMethods delivery, ShippingFeePayer? shippingFee, DateTimeOffset now)
    {
        Delivery = delivery;
        ShippingFee = DeliveryCodes.Ships(delivery) ? shippingFee : null;
        UpdatedAt = now;
    }

    public void AddImage(string storageKey, int width, int height, bool isCover)
    {
        _images.Add(new ListingImage(Guid.CreateVersion7(), Id, storageKey, width, height, (short)_images.Count, isCover, 0));
        ImageCount = _images.Count;
    }

    public void SetCategory(Guid categoryId, DateTimeOffset now)
    {
        CategoryId = categoryId;
        UpdatedAt = now;
    }

    public void SetPlace(string provinceCode, string? wardCode, Point location, DateTimeOffset now)
    {
        ProvinceCode = provinceCode;
        WardCode = wardCode;
        Location = location;
        UpdatedAt = now;
    }

    /// <summary>
    /// Đồng bộ ảnh theo đúng thứ tự người bán sắp xếp; ảnh đầu tiên là ảnh bìa (mục 4.1).
    /// Id ảnh = Id lượt tải lên, nên ảnh giữ nguyên khi sửa tin không bị xoá/tạo lại.
    /// </summary>
    public void SyncImages(IReadOnlyList<ListingImageInput> images, DateTimeOffset now)
    {
        _images.RemoveAll(i => images.All(n => n.Id != i.Id));
        for (short order = 0; order < images.Count; order++)
        {
            var input = images[order];
            var existing = _images.FirstOrDefault(i => i.Id == input.Id);
            if (existing is null)
            {
                _images.Add(new ListingImage(input.Id, Id, input.StorageKey, input.Width, input.Height, order, order == 0, input.Hash));
            }
            else
            {
                existing.Reorder(order, order == 0);
            }
        }

        ImageCount = _images.Count;
        UpdatedAt = now;
    }

    /// <summary>Gửi tin: có lý do phải duyệt tay thì sang "Chờ duyệt", không thì hiển thị ngay.</summary>
    public void Submit(DateTimeOffset now, int expireDays, IReadOnlyList<string> reviewFlags)
    {
        if (reviewFlags.Count == 0)
        {
            Publish(now, expireDays);
            return;
        }

        if (Status is not (ListingStatus.Draft or ListingStatus.Rejected or ListingStatus.Pending or ListingStatus.Active or ListingStatus.Hidden or ListingStatus.Expired))
        {
            throw new InvalidOperationException($"Không thể gửi duyệt tin ở trạng thái {Status}.");
        }

        Status = ListingStatus.Pending;
        StatusReason = null;
        ReviewFlags = [.. reviewFlags];
        UpdatedAt = now;
    }

    // ---------------------------------------------------------------- Quản trị (mục 7.3, 7.4)

    /// <summary>Kiểm duyệt viên duyệt tin chờ duyệt → hiển thị.</summary>
    public void Approve(DateTimeOffset now, int expireDays)
    {
        EnsureStatus(ListingStatus.Pending, "Tin không ở trạng thái chờ duyệt.");
        Publish(now, expireDays);
    }

    /// <summary>Từ chối tin chờ duyệt; người bán thấy lý do, sửa rồi gửi lại được.</summary>
    public void Reject(DateTimeOffset now, string reason)
    {
        EnsureStatus(ListingStatus.Pending, "Tin không ở trạng thái chờ duyệt.");
        Status = ListingStatus.Rejected;
        StatusReason = reason;
        ReviewFlags = [];
        UpdatedAt = now;
    }

    /// <summary>Gỡ tin vi phạm (bắt buộc lý do). Người bán không sửa/gửi lại được tin bị gỡ.</summary>
    public void Remove(DateTimeOffset now, string reason)
    {
        if (Status is ListingStatus.Removed or ListingStatus.Deleted or ListingStatus.Draft)
        {
            throw new InvalidOperationException("Tin đã bị gỡ hoặc đã xoá.");
        }

        Status = ListingStatus.Removed;
        StatusReason = reason;
        HoldReason = null;
        ReviewFlags = [];
        UpdatedAt = now;
    }

    /// <summary>Tạm ẩn tin đang hiển thị (đủ ngưỡng báo cáo / người bán bị khoá).</summary>
    public bool Suspend(DateTimeOffset now, string holdReason)
    {
        if (Status != ListingStatus.Active)
        {
            return false;
        }

        Status = ListingStatus.Suspended;
        HoldReason = holdReason;
        UpdatedAt = now;
        return true;
    }

    /// <summary>
    /// Hiện lại tin đã tạm ẩn hoặc gỡ nhầm. Hết hạn trong lúc ẩn thì chuyển "Hết hạn" (người bán bấm "Còn hàng").
    /// </summary>
    public void Restore(DateTimeOffset now)
    {
        if (Status is not (ListingStatus.Suspended or ListingStatus.Removed))
        {
            throw new InvalidOperationException("Chỉ khôi phục được tin đang tạm ẩn hoặc đã bị gỡ.");
        }

        Status = ExpiresAt is { } expires && expires <= now ? ListingStatus.Expired : ListingStatus.Active;
        StatusReason = null;
        HoldReason = null;
        UpdatedAt = now;
    }

    public void Hide(DateTimeOffset now)
    {
        EnsureStatus(ListingStatus.Active, "Chỉ ẩn được tin đang hiển thị.");
        Status = ListingStatus.Hidden;
        UpdatedAt = now;
    }

    /// <summary>Hiện lại tin đã ẩn. Quá hạn trong lúc ẩn thì chuyển "Hết hạn" (người bán bấm "Còn hàng" để gia hạn).</summary>
    public void Unhide(DateTimeOffset now)
    {
        EnsureStatus(ListingStatus.Hidden, "Tin không ở trạng thái đã ẩn.");
        Status = ExpiresAt is { } expires && expires <= now ? ListingStatus.Expired : ListingStatus.Active;
        UpdatedAt = now;
    }

    /// <summary>"Còn hàng": tin hết hạn hiện lại thêm một kỳ, lên đầu danh sách (mục 4.4).</summary>
    public void Renew(DateTimeOffset now, int expireDays)
    {
        EnsureStatus(ListingStatus.Expired, "Chỉ gia hạn được tin đã hết hạn.");
        Status = ListingStatus.Active;
        BumpedAt = now;
        ExpiresAt = now.AddDays(expireDays);
        ExpiryRemindedAt = null;
        UpdatedAt = now;
    }

    /// <summary>"Làm mới": đưa tin lên đầu danh sách (mục 4.3). Giới hạn tần suất do tầng ứng dụng kiểm.</summary>
    public void Bump(DateTimeOffset now)
    {
        EnsureStatus(ListingStatus.Active, "Chỉ làm mới được tin đang hiển thị.");
        BumpedAt = now;
        UpdatedAt = now;
    }

    public void SoftDelete(DateTimeOffset now)
    {
        if (Status is ListingStatus.Deleted or ListingStatus.Removed)
        {
            throw new InvalidOperationException("Tin đã bị xoá.");
        }

        Status = ListingStatus.Deleted;
        DeletedAt = now;
        UpdatedAt = now;
    }

    private void EnsureStatus(ListingStatus expected, string message)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException(message);
        }
    }

    public void Publish(DateTimeOffset now, int expireDays)
    {
        if (Status is not (ListingStatus.Draft or ListingStatus.Pending or ListingStatus.Rejected or ListingStatus.Expired or ListingStatus.Hidden))
        {
            throw new InvalidOperationException($"Không thể hiển thị tin ở trạng thái {Status}.");
        }

        var firstTime = PublishedAt is null;
        Status = ListingStatus.Active;
        StatusReason = null;
        ReviewFlags = [];
        PublishedAt ??= now;
        BumpedAt = now;
        ExpiresAt = now.AddDays(expireDays);
        ExpiryRemindedAt = null;
        UpdatedAt = now;
        Raise(new ListingPublished(Id, SellerId, CategoryId, now, firstTime));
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

    public void MarkExpiryReminded(DateTimeOffset now) => ExpiryRemindedAt = now;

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

    internal ListingImage(Guid id, Guid listingId, string storageKey, int width, int height, short sortOrder, bool isCover, long hash)
    {
        Id = id;
        ListingId = listingId;
        ImageHash = hash;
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

    /// <summary>dHash 64 bit để phát hiện đăng lại cùng ảnh (mục 4.1). 0: ảnh dữ liệu mẫu, không có hash.</summary>
    public long ImageHash { get; private set; }

    internal void Reorder(short sortOrder, bool isCover)
    {
        SortOrder = sortOrder;
        IsCover = isCover;
    }
}

public sealed record ListingImageInput(Guid Id, string StorageKey, int Width, int Height, long Hash);

/// <param name="FirstTime">Lần hiển thị đầu tiên của tin (không tính duyệt lại sau khi sửa, hiện lại sau khi ẩn): chỉ lúc này mới báo người theo dõi.</param>
public sealed record ListingPublished(Guid ListingId, Guid SellerId, Guid CategoryId, DateTimeOffset OccurredAt, bool FirstTime = false) : IDomainEvent;

public sealed record ListingSold(Guid ListingId, Guid SellerId, DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record ListingPriceDropped(Guid ListingId, Guid SellerId, decimal OldPrice, decimal NewPrice, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Tin đã lưu (mục 6.5). Đếm vào <see cref="Listing.FavoriteCount"/> và "HOT hôm nay".</summary>
public sealed class ListingFavorite
{
    private ListingFavorite() { }

    public ListingFavorite(Guid userId, Guid listingId, DateTimeOffset createdAt)
    {
        UserId = userId;
        ListingId = listingId;
        CreatedAt = createdAt;
    }

    public Guid UserId { get; private set; }
    public Guid ListingId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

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

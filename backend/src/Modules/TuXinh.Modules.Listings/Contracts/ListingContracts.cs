using TuXinh.Modules.Catalog.Contracts;
using TuXinh.SharedKernel.Paging;

namespace TuXinh.Modules.Listings.Contracts;

/// <summary>Thẻ tin trên lưới: ảnh, tiêu đề, giá, size, tình trạng, khu vực, "Làm mới … trước" (mục 5.2).</summary>
/// <param name="DistanceKm">Làm tròn ("~2 km", mục 3.4); chỉ có khi người dùng gửi vị trí.</param>
public sealed record ListingCard(
    long Seq,
    string Slug,
    string Title,
    decimal Price,
    bool IsNegotiable,
    string? Size,
    string? Condition,
    string? ConditionCode,
    string ProvinceName,
    string? WardName,
    double? DistanceKm,
    DateTimeOffset BumpedAt,
    string? CoverUrl,
    string Status,
    Guid SellerId);

public sealed record ImageUrls(string Small, string Medium, string Large, int Width, int Height);

public sealed record ListingAttributeValue(string Code, string Name, string? Group, string? Unit, IReadOnlyList<string> Values);

public sealed record SellerBlock(
    string DisplayName,
    string Username,
    string? AvatarUrl,
    bool PhoneVerified,
    bool IsFoundingSeller,
    DateTimeOffset JoinedAt,
    int ActiveListings,
    int SoldListings);

/// <summary>Trang người bán (mục 6.3). Không có SĐT/email.</summary>
public sealed record SellerProfile(
    string DisplayName,
    string Username,
    string? AvatarUrl,
    string? Bio,
    string? ProvinceName,
    bool PhoneVerified,
    bool IsFoundingSeller,
    DateTimeOffset JoinedAt,
    int ActiveListings,
    int SoldListings,
    string BuyerWarningLevel);

/// <param name="BuyerWarningLevel">"strong" khi người bán mới dưới 7 ngày hoặc chưa xác thực SĐT (mục 5.4), ngược lại "normal".</param>
/// <param name="Delivery">meetup / cod / prepaid; rỗng = tin cũ chưa khai báo.</param>
/// <param name="ShippingFee">buyer / seller / negotiable; null khi không ship.</param>
public sealed record ListingDetail(
    long Seq,
    string Slug,
    string Title,
    string Description,
    decimal Price,
    bool IsNegotiable,
    IReadOnlyList<string> Delivery,
    string? ShippingFee,
    string Status,
    IReadOnlyList<CategoryDto> Breadcrumb,
    IReadOnlyList<ListingAttributeValue> Attributes,
    string ProvinceName,
    string? WardName,
    IReadOnlyList<ImageUrls> Images,
    string? YoutubeId,
    DateTimeOffset? PublishedAt,
    DateTimeOffset BumpedAt,
    int FavoriteCount,
    SellerBlock Seller,
    string BuyerWarningLevel,
    IReadOnlyList<ListingCard> Similar);

public sealed record HomeFeed(
    IReadOnlyList<ListingCard> Hot,
    IReadOnlyList<ListingCard> Recent,
    IReadOnlyList<CategoryTreeNode> Categories);

public static class ListingSorts
{
    public const string Newest = "newest";
    public const string PriceAsc = "price_asc";
    public const string PriceDesc = "price_desc";
    public const string Nearest = "nearest";

    public static readonly string[] All = [Newest, PriceAsc, PriceDesc, Nearest];
}

/// <summary>Truy vấn danh sách, đã kiểm tra hợp lệ (ListingQueryParser) trước khi tới đây.</summary>
public sealed record ListingSearchQuery
{
    public string? Text { get; init; }
    public IReadOnlyList<Guid>? CategoryIds { get; init; }
    public string? ProvinceCode { get; init; }
    public string? WardCode { get; init; }
    public decimal? PriceMin { get; init; }
    public decimal? PriceMax { get; init; }

    /// <summary>Thuộc tính chọn: size=[M,L] → khớp một trong các giá trị.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Selects { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Thuộc tính số theo khoảng: waist_cm 64–70.</summary>
    public IReadOnlyDictionary<string, NumberRange> Ranges { get; init; } = new Dictionary<string, NumberRange>();

    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public double? RadiusKm { get; init; }
    public bool WithPhotosOnly { get; init; }

    /// <summary>Chỉ tin của người bán đã xác thực số điện thoại (mục 3.2).</summary>
    public bool VerifiedSellersOnly { get; init; }

    /// <summary>Mã bit <c>DeliveryMethods</c>: tin nhận ít nhất một trong các hình thức giao này. 0 = không lọc.</summary>
    public short DeliveryMask { get; init; }

    /// <summary>Chỉ tin người bán trả phí ship (freeship).</summary>
    public bool FreeShippingOnly { get; init; }
    public Guid? ExcludeListingId { get; init; }

    /// <summary>Không lấy tin của người này (thông báo tìm kiếm đã lưu: bỏ tin của chính người lưu).</summary>
    public Guid? ExcludeSellerId { get; init; }

    /// <summary>Chỉ tin hiển thị lần đầu sau mốc này (thông báo "có tin mới khớp tìm kiếm đã lưu").</summary>
    public DateTimeOffset? PublishedAfter { get; init; }

    /// <summary>
    /// Tìm gần đúng (chịu lỗi gõ, mục 3.3): dùng khi tìm đúng từ khoá không ra tin nào. Sắp theo độ giống, chỉ 1 trang.
    /// </summary>
    public bool Fuzzy { get; init; }

    /// <summary>Chỉ tin của một người bán (trang /shop/{username}). Guid.Empty = người bán không tồn tại → không có tin.</summary>
    public Guid? SellerId { get; init; }
    public string Sort { get; init; } = ListingSorts.Newest;
    public string? Cursor { get; init; }
    public int Limit { get; init; } = 24;

    public bool HasLocation => Latitude is not null && Longitude is not null;
}

public sealed record NumberRange(decimal? Min, decimal? Max);

/// <summary>Kết quả "xem số": Phone null = người bán ẩn số, chỉ liên hệ được qua Zalo (nếu có).</summary>
public sealed record ContactInfo(string? Phone, string? ZaloUrl);

/// <summary>
/// Tìm kiếm tin. Giai đoạn 1 chạy trên PostgreSQL; API chỉ gọi interface này,
/// nên chuyển sang Meilisearch sau này không sửa nơi gọi (mục 10).
/// </summary>
public interface IListingSearch
{
    Task<CursorPage<ListingCard>> SearchAsync(ListingSearchQuery query, CancellationToken ct);

    /// <summary>Đếm số tin khớp (bộ lọc "Xem N tin" trước khi áp dụng), tối đa <paramref name="cap"/> + 1.</summary>
    Task<int> CountAsync(ListingSearchQuery query, int cap, CancellationToken ct);
}

/// <summary>
/// Chỗ cắm sẵn cho tin VIP / ghim trả phí (module Promotion, giai đoạn sau): trả về tin chèn lên đầu trang 1.
/// Giai đoạn 1 dùng bản rỗng.
/// </summary>
public interface IPromotedListingsProvider
{
    Task<IReadOnlyList<long>> GetPromotedAsync(ListingSearchQuery query, int maxSlots, CancellationToken ct);
}

internal sealed class NoPromotedListings : IPromotedListingsProvider
{
    public Task<IReadOnlyList<long>> GetPromotedAsync(ListingSearchQuery query, int maxSlots, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<long>>([]);
}

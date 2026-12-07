using System.Text.Json;

namespace TuXinh.Modules.Listings.Application;

/// <summary>Nội dung tin người bán nhập (đăng mới hoặc sửa). Mọi trường đều kiểm tra lại ở server.</summary>
/// <param name="Attributes">Thuộc tính theo danh mục: {"size":"M","color":["black"],"waist_cm":68}.</param>
/// <param name="ImageIds">Ảnh theo thứ tự hiển thị; ảnh đầu tiên là ảnh bìa.</param>
/// <param name="Delivery">Hình thức giao: meetup / cod / prepaid (ít nhất 1).</param>
/// <param name="ShippingFee">Ai trả phí ship: buyer / seller / negotiable — bắt buộc khi có cod hoặc prepaid.</param>
public sealed record ListingInput(
    string? CategorySlug,
    string? Title,
    string? Description,
    decimal? Price,
    bool IsNegotiable,
    Dictionary<string, JsonElement>? Attributes,
    string? WardCode,
    string? YoutubeUrl,
    IReadOnlyList<Guid>? ImageIds,
    IReadOnlyList<string>? Delivery = null,
    string? ShippingFee = null);

/// <param name="AcceptCommitment">Ô cam kết (mục 4.5): thông tin trung thực, hàng hợp pháp, có quyền dùng ảnh, tự chịu trách nhiệm.</param>
/// <param name="CaptchaToken">Cloudflare Turnstile; bỏ qua nếu server chưa cấu hình.</param>
public sealed record SubmitListingRequest(ListingInput Listing, bool AcceptCommitment, string? CaptchaToken);

public sealed record SaveDraftRequest(JsonElement Data);

public sealed record DraftDto(JsonElement Data, DateTimeOffset UpdatedAt);

public sealed record UploadedImageDto(Guid Id, string Url, string ThumbUrl, int Width, int Height);

public sealed record SubmitResult(long Seq, string Slug, string Status);

public sealed record DuplicateInfo(long Seq, string Slug, string Title, string Status, DateTimeOffset? NextBumpAt);

public sealed record MyListingItem(
    long Seq,
    string Slug,
    string Title,
    decimal Price,
    bool IsNegotiable,
    string Status,
    string? StatusReason,
    string? CoverUrl,
    int Views,
    int Favorites,
    int Contacts,
    DateTimeOffset BumpedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? NextBumpAt,
    DateTimeOffset UpdatedAt);

/// <param name="PostedToday">Số tin đã đăng hôm nay (giờ Việt Nam) / giới hạn theo mức tài khoản (mục 4.1).</param>
public sealed record SellerQuota(int PostedToday, int DailyLimit, int BumpsToday, int BumpDailyLimit, int BumpCooldownHours);

public sealed record MyListingsPage(IReadOnlyList<MyListingItem> Items, IReadOnlyDictionary<string, int> Counts, SellerQuota Quota);

/// <summary>Tin để mở form sửa: dữ liệu đã lưu + ảnh, kèm nháp nếu đang sửa dở.</summary>
public sealed record EditableListing(long Seq, string Slug, string Status, string? StatusReason, ListingInput Data, string ProvinceCode,
    IReadOnlyList<UploadedImageDto> Images, DraftDto? Draft);

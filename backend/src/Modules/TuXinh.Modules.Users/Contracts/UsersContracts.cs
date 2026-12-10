using TuXinh.SharedKernel.Domain;

namespace TuXinh.Modules.Users.Contracts;

/// <summary>Thông tin công khai của người bán. Không bao giờ chứa số điện thoại/email.</summary>
public sealed record SellerSummary(
    Guid Id,
    string DisplayName,
    string Username,
    string? AvatarUrl,
    bool PhoneVerified,
    bool IsFoundingSeller,
    DateTimeOffset JoinedAt,
    string? Bio,
    string? ProvinceCode)
{
    /// <summary>Tài khoản dưới 7 ngày: trang chi tiết hiện cảnh báo nổi bật hơn (mục 5.4).</summary>
    public bool IsNewAccount(DateTimeOffset now) => now - JoinedAt < TimeSpan.FromDays(7);
}

public interface ISellerDirectory
{
    Task<IReadOnlyDictionary<Guid, SellerSummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    Task<SellerSummary?> GetByUsernameAsync(string username, CancellationToken ct);

    /// <summary>
    /// SĐT/Zalo để liên hệ. Chỉ gọi từ endpoint "xem số" (có giới hạn tần suất + ghi log), không đưa vào dữ liệu trang công khai.
    /// Null nếu người bán không còn hoạt động.
    /// </summary>
    Task<SellerContact?> GetContactAsync(Guid sellerId, CancellationToken ct);
}

/// <summary>Phone null: người bán chọn ẩn số (ShowPhone = false) hoặc chưa khai báo.</summary>
public sealed record SellerContact(string? Phone, string? ZaloUrl);

/// <summary>Điều kiện đăng tin của một tài khoản (mục 6.4, 6.7).</summary>
/// <param name="HasPendingConsents">Điều khoản/quy chế đã đổi phiên bản mà người dùng chưa đồng ý lại.</param>
/// <param name="IsStaff">Có vai trò quản trị (bất kỳ) — được đăng tin khi chỉ shop đăng (listing.posting_mode = "staff").</param>
public sealed record PosterStatus(bool Active, bool EmailVerified, bool PhoneVerified, bool HasPendingConsents, bool IsStaff);

public interface IPosterDirectory
{
    Task<PosterStatus?> GetAsync(Guid userId, CancellationToken ct);
}

/// <summary>Số liệu tài khoản cho dashboard quản trị (mục 7.5).</summary>
public interface IUserStats
{
    /// <summary>Số tài khoản mới theo kỳ. Khoá = ngày đầu kỳ theo giờ VN (date_trunc <paramref name="unit"/>: day | week | month).</summary>
    Task<IReadOnlyDictionary<DateOnly, int>> NewUsersAsync(string unit, DateOnly from, DateOnly toExclusive, CancellationToken ct);
}

/// <summary>Tài khoản bị quản trị khoá: module Listings tạm ẩn tin đang hiển thị của người này.</summary>
public sealed record UserLocked(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Tài khoản được mở khoá (tay hoặc hết hạn khoá): tin bị tạm ẩn vì khoá được hiện lại.</summary>
public sealed record UserUnlocked(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Thông tin tài khoản cho màn hình quản trị (có email — chỉ dùng trong endpoint quản trị).</summary>
public sealed record UserBrief(
    Guid Id,
    string DisplayName,
    string Username,
    string? Email,
    string Status,
    DateTimeOffset CreatedAt,
    bool EmailVerified,
    bool PhoneVerified,
    bool IsFoundingSeller,
    string? AvatarUrl);

public interface IUserLookup
{
    Task<IReadOnlyDictionary<Guid, UserBrief>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    /// <summary>Tìm theo email, tên đăng nhập, tên hiển thị hoặc SĐT (cho bộ lọc "tin của người bán" trong quản trị).</summary>
    Task<IReadOnlyList<Guid>> FindIdsAsync(string query, int limit, CancellationToken ct);
}

public static class NoticeCategories
{
    /// <summary>Tin được duyệt / bị từ chối / bị gỡ / tạm ẩn — tôn trọng cài đặt "email trạng thái tin".</summary>
    public const string ListingStatus = "listing_status";

    /// <summary>Kết quả xử lý báo cáo vi phạm gửi người báo cáo (mục 4.7).</summary>
    public const string ReportResult = "report_result";

    /// <summary>Tài khoản bị khoá / mở khoá — luôn gửi, gửi email ngay (không chờ gộp).</summary>
    public const string Account = "account";

    /// <summary>Người bán đang theo dõi đăng tin mới — cài đặt "email người bán theo dõi".</summary>
    public const string FollowedSeller = "followed_seller";

    /// <summary>Tin đã lưu giảm giá / đã bán — cài đặt "email tin yêu thích".</summary>
    public const string FavoriteChange = "favorite_change";

    /// <summary>Có tin khớp tìm kiếm đã lưu (mục 3.5) — cài đặt "email tìm kiếm đã lưu".</summary>
    public const string SavedSearch = "saved_search";

    /// <summary>Loại người dùng tắt được email (cài đặt tài khoản / link hủy đăng ký trong email). Loại khác luôn gửi.</summary>
    public static readonly string[] Optional = [ListingStatus, FollowedSeller, FavoriteChange, SavedSearch];
}

/// <summary>
/// Gửi thông báo cho người dùng (mục 6.5): luôn hiện trên chuông; email gộp 1 lần/ngày theo cài đặt của người dùng
/// (riêng <see cref="NoticeCategories.Account"/> gửi email ngay). Nơi gọi không cần biết kênh nào.
/// </summary>
public interface IAccountNotifier
{
    /// <param name="message">Chữ thuần (được HTML-encode khi đưa vào email).</param>
    /// <param name="linkPath">Đường dẫn trên web, vd "/tin-cua-toi".</param>
    Task NotifyAsync(Guid userId, string category, string subject, string message, string? linkPath, CancellationToken ct);

    /// <summary>Cùng một thông báo cho nhiều người (người theo dõi, người đã lưu tin): ghi một lần, không gọi lặp.</summary>
    Task NotifyManyAsync(IReadOnlyCollection<Guid> userIds, string category, string subject, string message, string? linkPath, CancellationToken ct);
}

/// <summary>Quan hệ giữa người dùng (theo dõi, chặn — mục 6.5, 6.6) cho module khác dùng.</summary>
public interface IUserRelations
{
    /// <summary>Người đang theo dõi người bán, trừ người đã chặn người bán đó và tài khoản không còn hoạt động.</summary>
    Task<IReadOnlyList<Guid>> GetFollowerIdsAsync(Guid sellerId, CancellationToken ct);

    /// <summary>Một trong hai đã chặn người kia → không liên hệ được qua nền tảng.</summary>
    Task<bool> IsBlockedEitherWayAsync(Guid a, Guid b, CancellationToken ct);

    /// <summary>Lọc bỏ người đã chặn <paramref name="sellerId"/> khỏi danh sách nhận thông báo về tin của người bán đó.</summary>
    Task<IReadOnlyList<Guid>> ExcludeBlockersAsync(IReadOnlyCollection<Guid> userIds, Guid sellerId, CancellationToken ct);
}

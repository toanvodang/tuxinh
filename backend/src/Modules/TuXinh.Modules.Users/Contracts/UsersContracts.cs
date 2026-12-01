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
public sealed record PosterStatus(bool Active, bool EmailVerified, bool PhoneVerified, bool HasPendingConsents);

public interface IPosterDirectory
{
    Task<PosterStatus?> GetAsync(Guid userId, CancellationToken ct);
}

namespace TuXinh.Modules.Users.Contracts;

/// <summary>Thông tin công khai của người bán. Không bao giờ chứa số điện thoại/email.</summary>
public sealed record SellerSummary(
    Guid Id,
    string DisplayName,
    string Username,
    string? AvatarUrl,
    bool PhoneVerified,
    bool IsFoundingSeller,
    DateTimeOffset JoinedAt)
{
    /// <summary>Tài khoản dưới 7 ngày: trang chi tiết hiện cảnh báo nổi bật hơn (mục 5.4).</summary>
    public bool IsNewAccount(DateTimeOffset now) => now - JoinedAt < TimeSpan.FromDays(7);
}

public interface ISellerDirectory
{
    Task<IReadOnlyDictionary<Guid, SellerSummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    Task<SellerSummary?> GetByUsernameAsync(string username, CancellationToken ct);
}

using TuXinh.SharedKernel.Domain;

namespace TuXinh.Modules.Users.Domain;

public enum UserStatus
{
    Active = 1,
    Locked = 2,
    Deleted = 3,
}

/// <summary>
/// Tài khoản người dùng. Mốc 1 chỉ cần phần hồ sơ công khai của người bán;
/// mật khẩu, đăng nhập mạng xã hội, phiên đăng nhập, bằng chứng đồng ý... thêm ở mốc 3.
/// </summary>
public sealed class User : Entity
{
    private User() { }

    public User(string email, string displayName, string username, DateTimeOffset createdAt)
    {
        Email = email;
        EmailNormalized = email.Trim().ToUpperInvariant();
        DisplayName = displayName;
        Username = username;
        CreatedAt = createdAt;
        Status = UserStatus.Active;
    }

    public string Email { get; private set; } = string.Empty;
    public string EmailNormalized { get; private set; } = string.Empty;
    public DateTimeOffset? EmailVerifiedAt { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Dùng trong URL trang người bán: /shop/{username}.</summary>
    public string Username { get; private set; } = string.Empty;

    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }

    /// <summary>Chỉ trả cho người mua đã đăng nhập, qua endpoint riêng có ghi log (mục 5.3).</summary>
    public string? Phone { get; set; }

    public DateTimeOffset? PhoneVerifiedAt { get; set; }
    public string? ZaloUrl { get; set; }
    public bool ShowPhone { get; set; } = true;
    public string? ProvinceCode { get; set; }

    /// <summary>Huy hiệu "Shop sáng lập" do admin cấp tay (mục 6.4).</summary>
    public bool IsFoundingSeller { get; set; }

    public UserStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

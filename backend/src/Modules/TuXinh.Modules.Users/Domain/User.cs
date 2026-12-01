using TuXinh.Modules.Users.Contracts;
using TuXinh.SharedKernel.Domain;

namespace TuXinh.Modules.Users.Domain;

public enum UserStatus
{
    Active = 1,
    Locked = 2,
    Deleted = 3,
}

/// <summary>
/// Tài khoản người dùng. Đăng nhập bằng email + mật khẩu và/hoặc Facebook, Zalo (<see cref="UserLogin"/>):
/// nhiều cách đăng nhập cùng vào một tài khoản (mục 6.1).
/// </summary>
public sealed class User : Entity
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private User() { }

    public User(string? email, string displayName, string username, DateTimeOffset createdAt)
    {
        SetEmail(email);
        DisplayName = displayName;
        Username = username;
        CreatedAt = createdAt;
        Status = UserStatus.Active;
    }

    /// <summary>Null khi đăng ký bằng Zalo/Facebook mà không chia sẻ email.</summary>
    public string? Email { get; private set; }
    public string? EmailNormalized { get; private set; }
    public DateTimeOffset? EmailVerifiedAt { get; set; }

    /// <summary>PBKDF2 (PasswordHasher của ASP.NET Core). Null: tài khoản chỉ đăng nhập bằng mạng xã hội.</summary>
    public string? PasswordHash { get; set; }

    public int FailedLoginCount { get; private set; }
    public DateTimeOffset? LockoutUntil { get; private set; }

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Dùng trong URL trang người bán: /shop/{username}.</summary>
    public string Username { get; set; } = string.Empty;

    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }

    /// <summary>Không bao giờ nằm trong dữ liệu trang công khai; chỉ trả qua endpoint "xem số" có giới hạn + ghi log (mục 5.3).</summary>
    public string? Phone { get; set; }

    public DateTimeOffset? PhoneVerifiedAt { get; set; }
    public string? ZaloUrl { get; set; }
    public bool ShowPhone { get; set; } = true;
    public string? ProvinceCode { get; set; }

    /// <summary>Loại email thông báo muốn nhận (mục 6.2, 6.5). Mặc định bật hết; email gộp theo ngày ở mốc 6.</summary>
    public bool EmailOnFollowedSeller { get; set; } = true;
    public bool EmailOnFavoriteChange { get; set; } = true;
    public bool EmailOnSavedSearch { get; set; } = true;
    public bool EmailOnListingStatus { get; set; } = true;

    /// <summary>Huy hiệu "Shop sáng lập" do admin cấp tay (mục 6.4).</summary>
    public bool IsFoundingSeller { get; set; }

    public UserStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Khoá bởi quản trị (mục 7.2): hết hạn thì job tự mở. Null + Status Locked = khoá vĩnh viễn.</summary>
    public DateTimeOffset? LockedUntil { get; private set; }

    public string? LockReason { get; private set; }
    public DateTimeOffset? LockedAt { get; private set; }

    /// <summary>Vai trò quản trị (<see cref="TuXinh.SharedKernel.Auth.AdminRoles"/>), null = người dùng thường.</summary>
    public string? AdminRole { get; set; }

    /// <summary>Bí mật TOTP (app Authenticator) đã mã hoá bằng DataProtection. Có giá trị nhưng chưa bật = đang cài đặt.</summary>
    public string? TotpSecret { get; private set; }

    public DateTimeOffset? TotpEnabledAt { get; private set; }

    /// <summary>Bước thời gian (30 giây) của mã đã dùng gần nhất: mỗi mã chỉ dùng được một lần.</summary>
    public long TotpLastStep { get; private set; }

    /// <summary>SHA-256 của mã khôi phục chưa dùng (dùng khi mất điện thoại).</summary>
    public List<string> RecoveryCodeHashes { get; private set; } = [];

    public bool TwoFactorEnabled => TotpEnabledAt is not null;

    /// <summary>Khoá tài khoản (mục 7.2). <paramref name="until"/> null = vĩnh viễn. Tin đang hiển thị được module Listings tạm ẩn.</summary>
    public void Lock(DateTimeOffset now, DateTimeOffset? until, string reason)
    {
        Status = UserStatus.Locked;
        LockedAt = now;
        LockedUntil = until;
        LockReason = reason;
        Raise(new UserLocked(Id, now));
    }

    public void Unlock(DateTimeOffset now)
    {
        if (Status != UserStatus.Locked)
        {
            return;
        }

        Status = UserStatus.Active;
        LockedAt = null;
        LockedUntil = null;
        LockReason = null;
        Raise(new UserUnlocked(Id, now));
    }

    public void BeginTotpSetup(string protectedSecret)
    {
        TotpSecret = protectedSecret;
        TotpEnabledAt = null;
        TotpLastStep = 0;
    }

    public void EnableTotp(DateTimeOffset now, long step, IEnumerable<string> recoveryCodeHashes)
    {
        TotpEnabledAt = now;
        TotpLastStep = step;
        RecoveryCodeHashes = recoveryCodeHashes.ToList();
    }

    public void MarkTotpUsed(long step) => TotpLastStep = step;

    public bool UseRecoveryCode(string hash) => RecoveryCodeHashes.Remove(hash);

    public void ResetTotp()
    {
        TotpSecret = null;
        TotpEnabledAt = null;
        TotpLastStep = 0;
        RecoveryCodeHashes = [];
    }

    public bool IsLockedOut(DateTimeOffset now) => LockoutUntil is { } until && until > now;

    public void SetEmail(string? email)
    {
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        EmailNormalized = NormalizeEmail(Email);
        EmailVerifiedAt = null;
    }

    public static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToUpperInvariant();

    /// <summary>Sai mật khẩu 5 lần liên tiếp → khoá tạm 15 phút (mục 6.1). Trả true nếu lần này làm tài khoản bị khoá.</summary>
    public bool RegisterFailedLogin(DateTimeOffset now)
    {
        FailedLoginCount++;
        if (FailedLoginCount < MaxFailedLogins)
        {
            return false;
        }

        FailedLoginCount = 0;
        LockoutUntil = now + LockoutDuration;
        return true;
    }

    public void RegisterSuccessfulLogin()
    {
        FailedLoginCount = 0;
        LockoutUntil = null;
    }
}

/// <summary>Một cách đăng nhập bằng mạng xã hội gắn vào tài khoản: (facebook, id người dùng Facebook).</summary>
public sealed class UserLogin
{
    private UserLogin() { }

    public UserLogin(Guid userId, string provider, string providerKey, string? providerName, DateTimeOffset now)
    {
        UserId = userId;
        Provider = provider;
        ProviderKey = providerKey;
        ProviderName = providerName is { Length: > 100 } ? providerName[..100] : providerName;
        CreatedAt = now;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid UserId { get; private set; }

    /// <summary>"facebook" | "zalo".</summary>
    public string Provider { get; private set; } = string.Empty;

    public string ProviderKey { get; private set; } = string.Empty;

    /// <summary>Tên trên mạng xã hội, chỉ để người dùng nhận ra tài khoản đã liên kết.</summary>
    public string? ProviderName { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>
/// Một phiên đăng nhập (một trình duyệt / thiết bị). Refresh token xoay vòng: mỗi lần dùng đổi token mới, chỉ lưu hash.
/// Token cũ bị dùng lại sau thời gian ân hạn = dấu hiệu bị đánh cắp → thu hồi cả phiên.
/// Người dùng xem danh sách phiên và đăng xuất từ xa (mục 6.8).
/// </summary>
public sealed class UserSession
{
    /// <summary>Hai tab cùng lúc làm mới token bằng cùng một cookie cũ: cho qua trong khoảng này thay vì coi là bị đánh cắp.</summary>
    public static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(30);

    private UserSession() { }

    public UserSession(Guid userId, string method, string tokenHash, DateTimeOffset now, TimeSpan lifetime, string? ip, string? userAgent)
    {
        UserId = userId;
        Method = method;
        TokenHash = tokenHash;
        CreatedAt = now;
        LastSeenAt = now;
        ExpiresAt = now + lifetime;
        Ip = ip;
        UserAgent = userAgent is { Length: > 300 } ? userAgent[..300] : userAgent;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid UserId { get; private set; }

    /// <summary>"password" | "facebook" | "zalo".</summary>
    public string Method { get; private set; } = string.Empty;

    public string TokenHash { get; private set; } = string.Empty;
    public string? PreviousTokenHash { get; private set; }
    public DateTimeOffset? RotatedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastSeenAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? Ip { get; private set; }
    public string? UserAgent { get; private set; }

    /// <summary>Thời điểm phiên này qua xác thực 2 lớp (mở khoá trang quản trị). Đăng nhập lại = phải nhập mã lại.</summary>
    public DateTimeOffset? MfaAt { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void MarkMfa(DateTimeOffset now) => MfaAt = now;

    /// <summary>Hạn trượt: mỗi lần làm mới gia hạn thêm <paramref name="lifetime"/>.</summary>
    public void Rotate(string newTokenHash, DateTimeOffset now, TimeSpan lifetime, string? ip)
    {
        PreviousTokenHash = TokenHash;
        TokenHash = newTokenHash;
        RotatedAt = now;
        LastSeenAt = now;
        ExpiresAt = now + lifetime;
        Ip = ip;
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

public static class UserTokenPurpose
{
    public const string VerifyEmail = "verify_email";
    public const string ResetPassword = "reset_password";

    /// <summary>Đăng nhập Facebook/Zalo lần đầu: giữ thông tin mạng xã hội trong lúc người dùng tích đồng ý điều khoản.</summary>
    public const string ExternalSignup = "external_signup";
}

/// <summary>Token dùng một lần gửi qua email / link (chỉ lưu hash SHA-256).</summary>
public sealed class UserToken
{
    private UserToken() { }

    public UserToken(Guid? userId, string purpose, string tokenHash, DateTimeOffset now, TimeSpan lifetime, string? payload = null)
    {
        UserId = userId;
        Purpose = purpose;
        TokenHash = tokenHash;
        CreatedAt = now;
        ExpiresAt = now + lifetime;
        Payload = payload;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid? UserId { get; private set; }
    public string Purpose { get; private set; } = string.Empty;
    public string TokenHash { get; private set; } = string.Empty;

    /// <summary>JSON tuỳ mục đích (vd thông tin mạng xã hội khi đăng ký lần đầu).</summary>
    public string? Payload { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }

    public bool IsUsable(DateTimeOffset now) => UsedAt is null && ExpiresAt > now;

    public void MarkUsed(DateTimeOffset now) => UsedAt = now;
}

public static class LegalDocuments
{
    public const string Terms = "terms";
    public const string Rules = "rules";
    public const string Privacy = "privacy";

    public static readonly string[] All = [Terms, Rules, Privacy];
}

/// <summary>
/// Bằng chứng đồng ý (mục 6.7): tài khoản, văn bản, phiên bản, thời điểm, IP, user agent. Chỉ thêm, không sửa;
/// rút lại đồng ý = điền <see cref="WithdrawnAt"/>.
/// </summary>
public sealed class UserConsent
{
    private UserConsent() { }

    public UserConsent(Guid userId, string document, string version, DateTimeOffset now, string? ip, string? userAgent)
    {
        UserId = userId;
        Document = document;
        Version = version;
        AcceptedAt = now;
        Ip = ip;
        UserAgent = userAgent is { Length: > 300 } ? userAgent[..300] : userAgent;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid UserId { get; private set; }
    public string Document { get; private set; } = string.Empty;
    public string Version { get; private set; } = string.Empty;
    public DateTimeOffset AcceptedAt { get; private set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
    public string? Ip { get; private set; }
    public string? UserAgent { get; private set; }
}

/// <summary>Lưu vết tài khoản (mục 6.8): đăng nhập, đổi thông tin (trường, cũ → mới), đổi mật khẩu, liên kết...</summary>
public sealed class UserAuditEntry
{
    private UserAuditEntry() { }

    public UserAuditEntry(Guid userId, string action, DateTimeOffset now, string? ip, string? userAgent,
        string? field = null, string? oldValue = null, string? newValue = null)
    {
        UserId = userId;
        Action = action;
        At = now;
        Ip = ip;
        UserAgent = userAgent is { Length: > 300 } ? userAgent[..300] : userAgent;
        Field = field;
        OldValue = Truncate(oldValue);
        NewValue = Truncate(newValue);
    }

    public long Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string? Field { get; private set; }
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }
    public DateTimeOffset At { get; private set; }
    public string? Ip { get; private set; }
    public string? UserAgent { get; private set; }

    private static string? Truncate(string? value) => value is { Length: > 500 } ? value[..500] : value;
}

public static class AuditActions
{
    public const string Register = "register";
    public const string LoginSuccess = "login.success";
    public const string LoginFailed = "login.failed";
    public const string LoginLocked = "login.locked";
    public const string Logout = "logout";
    public const string SessionRevoked = "session.revoked";
    public const string TokenReuse = "session.token_reuse";
    public const string ProfileChanged = "profile.changed";
    public const string SettingsChanged = "settings.changed";
    public const string PasswordChanged = "password.changed";
    public const string PasswordReset = "password.reset";
    public const string EmailVerified = "email.verified";
    public const string EmailChanged = "email.changed";
    public const string LoginLinked = "login.linked";
    public const string LoginUnlinked = "login.unlinked";
    public const string ConsentAccepted = "consent.accepted";
    public const string TwoFactorEnabled = "2fa.enabled";
    public const string TwoFactorVerified = "2fa.verified";
    public const string TwoFactorFailed = "2fa.failed";
    public const string TwoFactorRecoveryUsed = "2fa.recovery_used";
    public const string TwoFactorReset = "2fa.reset";
    public const string LockedByAdmin = "account.locked";
    public const string UnlockedByAdmin = "account.unlocked";
    public const string RoleChanged = "admin.role_changed";
}

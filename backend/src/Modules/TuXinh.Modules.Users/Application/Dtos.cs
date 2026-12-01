namespace TuXinh.Modules.Users.Application;

// ---- Request ----

/// <param name="AcceptTerms">Điều khoản sử dụng + Quy chế hoạt động (một ô tích).</param>
/// <param name="AcceptPrivacy">Ô riêng: đồng ý xử lý dữ liệu cá nhân, không tích sẵn (mục 6.7).</param>
public sealed record RegisterRequest(string Email, string Password, string DisplayName, bool AcceptTerms, bool AcceptPrivacy);

public sealed record LoginRequest(string Email, string Password);

/// <summary>App mobile gửi refresh token trong body; web để trống (dùng cookie).</summary>
public sealed record RefreshRequest(string? RefreshToken);

public sealed record TokenRequest(string Token);

public sealed record EmailRequest(string Email);

public sealed record ResetPasswordRequest(string Token, string Password);

public sealed record ExternalCompleteRequest(string Ticket, string DisplayName, bool AcceptTerms, bool AcceptPrivacy);

public sealed record UpdateProfileRequest(
    string DisplayName,
    string Username,
    string? Bio,
    string? Phone,
    string? ZaloUrl,
    string? ProvinceCode);

public sealed record UpdateSettingsRequest(
    bool ShowPhone,
    bool EmailOnFollowedSeller,
    bool EmailOnFavoriteChange,
    bool EmailOnSavedSearch,
    bool EmailOnListingStatus);

/// <param name="CurrentPassword">Bắt buộc nếu tài khoản đã có mật khẩu; tài khoản chỉ dùng Facebook/Zalo thì đặt mật khẩu lần đầu.</param>
public sealed record ChangePasswordRequest(string? CurrentPassword, string NewPassword);

public sealed record ChangeEmailRequest(string Email, string? CurrentPassword);

public sealed record AcceptConsentsRequest(IReadOnlyList<string> Documents);

// ---- Response ----

public sealed record PendingConsentDto(string Document, string Version);

public sealed record LinkedLoginDto(string Provider, string? Name, DateTimeOffset LinkedAt);

public sealed record EmailPrefsDto(bool FollowedSeller, bool FavoriteChange, bool SavedSearch, bool ListingStatus);

/// <summary>Thông tin tài khoản của chính người đang đăng nhập (có SĐT, email — không bao giờ cache công khai).</summary>
public sealed record MeDto(
    Guid Id,
    string? Email,
    bool EmailVerified,
    string DisplayName,
    string Username,
    string? AvatarUrl,
    string? Bio,
    string? Phone,
    bool PhoneVerified,
    bool ShowPhone,
    string? ZaloUrl,
    string? ProvinceCode,
    bool HasPassword,
    IReadOnlyList<LinkedLoginDto> Logins,
    EmailPrefsDto EmailPrefs,
    IReadOnlyList<PendingConsentDto> PendingConsents,
    DateTimeOffset CreatedAt,
    string? AdminRole,
    bool TwoFactorEnabled);

/// <param name="AccessToken">Chỉ trả khi request có header X-Auth-Mode: token (app mobile). Web nhận qua cookie HttpOnly.</param>
public sealed record AuthResponse(MeDto User, string? AccessToken = null, string? RefreshToken = null, DateTimeOffset? AccessTokenExpiresAt = null);

public sealed record SessionDto(Guid Id, string Method, string? Device, string? Ip, DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt, bool IsCurrent);

public sealed record AuditEntryDto(string Action, string? Field, string? OldValue, string? NewValue, DateTimeOffset At, string? Ip, string? Device);

public sealed record ExternalSignupInfo(string Provider, string? Name, string? Email);

public sealed record ProviderDto(string Name, string Label);

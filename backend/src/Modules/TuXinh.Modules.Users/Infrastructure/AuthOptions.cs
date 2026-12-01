namespace TuXinh.Modules.Users.Infrastructure;

/// <summary>Cấu hình "Auth" (appsettings / biến môi trường Auth__...). Bí mật chỉ đặt trong biến môi trường.</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    public JwtOptions Jwt { get; set; } = new();

    /// <summary>Hạn trượt của phiên: không mở web quá số ngày này thì phải đăng nhập lại.</summary>
    public int SessionDays { get; set; } = 30;

    /// <summary>Địa chỉ web (Next.js) để dựng link trong email và chuyển về sau khi đăng nhập Facebook/Zalo.</summary>
    public string WebBaseUrl { get; set; } = "http://localhost:3000";

    /// <summary>Địa chỉ công khai của API: dựng redirect_uri khai báo với Facebook/Zalo. Trống = lấy theo request.</summary>
    public string? ApiBaseUrl { get; set; }

    /// <summary>
    /// Email được tự cấp vai trò quản trị viên lúc khởi động khi hệ thống CHƯA có quản trị viên nào (lần cài đặt đầu tiên).
    /// Tài khoản phải tồn tại và đã xác thực email. Biến môi trường: Auth__BootstrapAdminEmails__0=...
    /// </summary>
    public string[] BootstrapAdminEmails { get; set; } = [];

    public OAuthAppOptions Facebook { get; set; } = new();
    public OAuthAppOptions Zalo { get; set; } = new();
}

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "tuxinh";
    public string Audience { get; set; } = "tuxinh";

    /// <summary>Khoá ký HMAC-SHA256, tối thiểu 32 byte. Production bắt buộc đặt qua Auth__Jwt__SigningKey.</summary>
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>JWT ngắn hạn (mục 6.1): lộ token thì cũng chỉ dùng được vài phút.</summary>
    public int AccessTokenMinutes { get; set; } = 15;
}

/// <summary>Ứng dụng Facebook (App ID / App Secret) hoặc Zalo (App ID / Secret Key). Để trống = tắt nút đăng nhập đó.</summary>
public sealed class OAuthAppOptions
{
    public string? AppId { get; set; }
    public string? AppSecret { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(AppSecret);
}

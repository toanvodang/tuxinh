namespace TuXinh.SharedKernel.Http;

/// <summary>Tên các chính sách giới hạn tần suất. Host định nghĩa, module dùng qua RequireRateLimiting(...).</summary>
public static class RateLimitPolicies
{
    /// <summary>Ghi sự kiện (lượt xem, bấm liên hệ): nhiều nhưng rẻ.</summary>
    public const string Events = "events";

    /// <summary>Thao tác nhạy cảm (đăng ký, quên mật khẩu, đổi mật khẩu/email, gửi OTP): 10/phút/IP.</summary>
    public const string Sensitive = "sensitive";

    /// <summary>
    /// Đăng nhập: 30/phút/IP. Nới hơn Sensitive vì nhà mạng di động cho nhiều thuê bao dùng chung 1 IP;
    /// chống dò mật khẩu đã có lớp khoá theo tài khoản (sai 5 lần → khoá 15 phút).
    /// </summary>
    public const string Login = "login";

    /// <summary>Xem SĐT người bán: 30/phút, đếm theo tài khoản nếu đã đăng nhập, theo IP nếu là khách.</summary>
    public const string Contact = "contact";

    /// <summary>Thao tác ghi của người đã đăng nhập (tải ảnh, đăng/sửa tin, làm mới...): 60/phút theo tài khoản.</summary>
    public const string UserWrite = "user-write";
}

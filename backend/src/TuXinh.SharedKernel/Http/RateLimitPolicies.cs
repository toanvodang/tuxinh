namespace TuXinh.SharedKernel.Http;

/// <summary>Tên các chính sách giới hạn tần suất. Host định nghĩa, module dùng qua RequireRateLimiting(...).</summary>
public static class RateLimitPolicies
{
    /// <summary>Ghi sự kiện (lượt xem, bấm liên hệ): nhiều nhưng rẻ.</summary>
    public const string Events = "events";

    /// <summary>Thao tác nhạy cảm (đăng nhập, gửi OTP, đăng tin): chặt.</summary>
    public const string Sensitive = "sensitive";
}

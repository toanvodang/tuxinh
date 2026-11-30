namespace TuXinh.SharedKernel.Email;

/// <param name="TextBody">Bản chữ thuần cho trình đọc email không hiện HTML.</param>
public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Xếp email vào hàng đợi gửi nền (Hangfire, tự thử lại khi máy chủ email lỗi): request không phải chờ SMTP.
/// Đổi nhà cung cấp (SMTP, API của dịch vụ gửi mail) chỉ đổi phần cài đặt, không sửa nơi gọi.
/// </summary>
public interface IEmailQueue
{
    void Enqueue(EmailMessage message);
}

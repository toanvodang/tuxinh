using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using Hangfire;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuXinh.SharedKernel.Email;

namespace TuXinh.Persistence.Email;

public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>Máy dev: Mailpit (localhost:1025, không mật khẩu). Production: SMTP của dịch vụ gửi mail.</summary>
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public bool EnableSsl { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@tuxinh.local";
    public string FromName { get; set; } = "Tủ Xinh";
}

internal sealed class HangfireEmailQueue(IBackgroundJobClient jobs) : IEmailQueue
{
    public void Enqueue(EmailMessage message) =>
        jobs.Enqueue<SendEmailJob>(j => j.SendAsync(message, CancellationToken.None));
}

internal sealed class SendEmailJob(IOptions<EmailOptions> options, ILogger<SendEmailJob> logger)
{
    // Hangfire tự thử lại khi lỗi (mặc định 10 lần, giãn dần). Link trong email còn hạn 1–24 giờ nên 4 lần là đủ.
    [AutomaticRetry(Attempts = 4)]
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        using var mail = new MailMessage
        {
            From = new MailAddress(o.FromAddress, o.FromName),
            Subject = message.Subject,
            SubjectEncoding = System.Text.Encoding.UTF8,
            BodyEncoding = System.Text.Encoding.UTF8,
            Body = message.TextBody,
        };
        mail.To.Add(message.To);
        foreach (var (name, value) in message.Headers ?? new Dictionary<string, string>())
        {
            mail.Headers.Add(name, value);
        }

        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.HtmlBody, System.Text.Encoding.UTF8, MediaTypeNames.Text.Html));

        using var smtp = new SmtpClient(o.Host, o.Port) { EnableSsl = o.EnableSsl };
        if (!string.IsNullOrEmpty(o.Username))
        {
            smtp.Credentials = new NetworkCredential(o.Username, o.Password);
        }

        await smtp.SendMailAsync(mail, ct);
        // Không log địa chỉ người nhận đầy đủ (dữ liệu cá nhân).
        logger.LogInformation("Email sent: {Subject} to {Domain}", message.Subject, message.To[(message.To.IndexOf('@') + 1)..]);
    }
}

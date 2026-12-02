namespace TuXinh.Modules.Users.Domain;

/// <summary>Theo dõi người bán (mục 6.5): người bán đăng tin mới → người theo dõi nhận thông báo.</summary>
public sealed class UserFollow
{
    private UserFollow() { }

    public UserFollow(Guid followerId, Guid sellerId, DateTimeOffset createdAt)
    {
        FollowerId = followerId;
        SellerId = sellerId;
        CreatedAt = createdAt;
    }

    public Guid FollowerId { get; private set; }
    public Guid SellerId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>
/// Chặn người dùng (mục 6.6): người chặn không thấy tin của người bị chặn; người bị chặn không lấy được SĐT/Zalo
/// của người chặn qua nền tảng. Chặn là một chiều nhưng việc liên hệ bị chặn cả hai chiều.
/// </summary>
public sealed class UserBlock
{
    private UserBlock() { }

    public UserBlock(Guid blockerId, Guid blockedId, DateTimeOffset createdAt)
    {
        BlockerId = blockerId;
        BlockedId = blockedId;
        CreatedAt = createdAt;
    }

    public Guid BlockerId { get; private set; }
    public Guid BlockedId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

public enum NotificationEmailStatus
{
    /// <summary>Chờ email gộp cuối ngày.</summary>
    Pending = 1,
    Sent = 2,

    /// <summary>Không gửi email: người dùng tắt loại này, chưa xác thực email, hoặc thông báo đã đọc trên web trước giờ gộp.</summary>
    Skipped = 3,
}

/// <summary>Một thông báo trên chuông (mục 6.5). Email: gửi ngay (tài khoản) hoặc gộp theo ngày (còn lại).</summary>
public sealed class Notification
{
    private Notification() { }

    public Notification(Guid userId, string category, string title, string body, string? linkPath, DateTimeOffset createdAt, NotificationEmailStatus emailStatus)
    {
        UserId = userId;
        Category = category;
        Title = title;
        Body = body;
        LinkPath = linkPath;
        CreatedAt = createdAt;
        EmailStatus = emailStatus;
    }

    /// <summary>Số tăng dần: khoá phân trang và để đánh dấu "đã đọc tới đây".</summary>
    public long Id { get; private set; }

    public Guid UserId { get; private set; }
    public string Category { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;

    /// <summary>Chữ thuần.</summary>
    public string Body { get; private set; } = string.Empty;

    /// <summary>Đường dẫn nội bộ trên web ("/tin/…"), không bao giờ là link ngoài.</summary>
    public string? LinkPath { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; set; }
    public NotificationEmailStatus EmailStatus { get; set; }
    public DateTimeOffset? EmailedAt { get; set; }
}

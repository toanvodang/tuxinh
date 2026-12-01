namespace TuXinh.Modules.Listings.Domain;

/// <summary>
/// Ảnh người bán tải lên khi soạn tin (đã xử lý, đã nằm trên kho ảnh). Gắn vào tin khi đăng/sửa;
/// ảnh không được gắn sau 3 ngày thì job dọn khỏi kho.
/// </summary>
public sealed class ListingUpload
{
    private ListingUpload() { }

    public ListingUpload(Guid ownerId, string storageKey, int width, int height, long hash, long bytes, DateTimeOffset now)
    {
        OwnerId = ownerId;
        StorageKey = storageKey;
        Width = width;
        Height = height;
        Hash = hash;
        Bytes = bytes;
        CreatedAt = now;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid OwnerId { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public long Hash { get; private set; }

    /// <summary>Tổng dung lượng 3 bản WebP (thống kê chi phí lưu trữ).</summary>
    public long Bytes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Tin đang dùng ảnh này (null: chưa đăng).</summary>
    public Guid? ListingId { get; private set; }

    public void AttachTo(Guid listingId) => ListingId = listingId;
}

/// <summary>
/// Bản nháp tự lưu (mục 4.1: mỗi 10 giây và khi rời trang). Mỗi người một nháp cho tin mới,
/// và một nháp cho mỗi tin đang sửa. Nội dung là trạng thái form (JSON) — chỉ kiểm tra đầy đủ khi bấm Đăng.
/// </summary>
public sealed class ListingDraft
{
    private ListingDraft() { }

    public ListingDraft(Guid ownerId, Guid? listingId, string data, DateTimeOffset now)
    {
        OwnerId = ownerId;
        ListingId = listingId;
        Data = data;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid OwnerId { get; private set; }
    public Guid? ListingId { get; private set; }
    public string Data { get; private set; } = "{}";
    public DateTimeOffset UpdatedAt { get; private set; }

    public void Save(string data, DateTimeOffset now)
    {
        Data = data;
        UpdatedAt = now;
    }
}

/// <summary>Lịch sử tin (mục 4.6): mỗi lần đăng / sửa / xoá lưu một bản chụp nội dung, giá, ảnh. Chỉ admin xem.</summary>
public sealed class ListingVersion
{
    private ListingVersion() { }

    public ListingVersion(Guid listingId, int version, string action, string snapshot, Guid changedBy, DateTimeOffset now)
    {
        ListingId = listingId;
        Version = version;
        Action = action;
        Snapshot = snapshot;
        ChangedBy = changedBy;
        CreatedAt = now;
    }

    public long Id { get; private set; }
    public Guid ListingId { get; private set; }
    public int Version { get; private set; }

    /// <summary>"create" | "edit" | "delete" | "sold" ...</summary>
    public string Action { get; private set; } = string.Empty;

    public string Snapshot { get; private set; } = "{}";
    public Guid ChangedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>
/// Bằng chứng cam kết khi đăng tin (mục 4.5): tài khoản, tin, thời điểm, IP, trình duyệt, phiên bản lời cam kết
/// và phiên bản nội dung tin lúc cam kết.
/// </summary>
public sealed class ListingCommitment
{
    private ListingCommitment() { }

    public ListingCommitment(Guid listingId, Guid userId, string commitmentVersion, int contentVersion, DateTimeOffset now, string? ip, string? userAgent)
    {
        ListingId = listingId;
        UserId = userId;
        CommitmentVersion = commitmentVersion;
        ContentVersion = contentVersion;
        At = now;
        Ip = ip;
        UserAgent = userAgent is { Length: > 300 } ? userAgent[..300] : userAgent;
    }

    public long Id { get; private set; }
    public Guid ListingId { get; private set; }
    public Guid UserId { get; private set; }
    public string CommitmentVersion { get; private set; } = string.Empty;
    public int ContentVersion { get; private set; }
    public DateTimeOffset At { get; private set; }
    public string? Ip { get; private set; }
    public string? UserAgent { get; private set; }
}

/// <summary>Nhật ký "Làm mới" (mục 4.3): thống kê và định giá gói trả phí sau này.</summary>
public sealed class ListingBump
{
    private ListingBump() { }

    public ListingBump(Guid listingId, Guid userId, DateTimeOffset now)
    {
        ListingId = listingId;
        UserId = userId;
        At = now;
    }

    public long Id { get; private set; }
    public Guid ListingId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset At { get; private set; }
}

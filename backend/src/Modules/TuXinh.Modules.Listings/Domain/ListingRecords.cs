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

public static class KeywordSeverity
{
    /// <summary>Chặn hẳn: tin không gửi được, người bán thấy từ bị chặn.</summary>
    public const string Block = "block";

    /// <summary>Chỉ cảnh báo: tin vẫn gửi được nhưng chuyển duyệt tay (chế độ kết hợp).</summary>
    public const string Review = "review";
}

/// <summary>Từ khoá cấm (mục 7.3). Khớp không dấu, không phân biệt hoa thường, cả kiểu viết tách "h.à.n.g g.i.ả".</summary>
public sealed class BannedKeyword
{
    private BannedKeyword() { }

    public BannedKeyword(string phrase, string normalized, string severity, string? note, Guid createdBy, DateTimeOffset now)
    {
        Phrase = phrase;
        Normalized = normalized;
        Severity = severity;
        Note = note;
        CreatedBy = createdBy;
        CreatedAt = now;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Phrase { get; private set; } = string.Empty;

    /// <summary>Dạng chuẩn hoá để khớp (không dấu, chữ thường, các từ cách nhau 1 khoảng trắng). Duy nhất.</summary>
    public string Normalized { get; private set; } = string.Empty;

    public string Severity { get; set; } = KeywordSeverity.Block;
    public string? Note { get; set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

public enum ReportStatus
{
    Open = 1,

    /// <summary>Báo cáo đúng — đã xử lý (gỡ tin, nhắc nhở, khoá tài khoản...).</summary>
    Upheld = 2,

    /// <summary>Không vi phạm.</summary>
    Dismissed = 3,
}

public static class ReportReasons
{
    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        ["scam"] = "Lừa đảo",
        ["fake"] = "Hàng giả, hàng nhái",
        ["wrong_category"] = "Sai danh mục",
        ["duplicate"] = "Trùng lặp",
        ["offensive"] = "Nội dung phản cảm",
        ["other"] = "Khác",
    };
}

/// <summary>
/// Báo cáo vi phạm (mục 4.7) trên một tin hoặc một người bán. Nhiều người khác nhau báo cáo cùng tin (đủ ngưỡng) → tin tự tạm ẩn.
/// Người báo cáo nhận thông báo kết quả khi kiểm duyệt viên xử lý xong (mục 7.4).
/// </summary>
public sealed class ListingReport
{
    private ListingReport() { }

    public ListingReport(Guid? listingId, Guid sellerId, Guid reporterId, string reason, string? note, DateTimeOffset now, string? ip)
    {
        ListingId = listingId;
        SellerId = sellerId;
        ReporterId = reporterId;
        Reason = reason;
        Note = note;
        CreatedAt = now;
        Ip = ip;
        Status = ReportStatus.Open;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>Null: báo cáo người bán (từ trang shop), không gắn tin cụ thể.</summary>
    public Guid? ListingId { get; private set; }

    /// <summary>Người bán bị báo cáo (luôn có, kể cả báo cáo tin) — để gộp theo người bán và quy tắc "tài khoản từng bị báo cáo".</summary>
    public Guid SellerId { get; private set; }

    public Guid ReporterId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string? Note { get; private set; }
    public ReportStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? Ip { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public string? Resolution { get; private set; }

    public void Resolve(ReportStatus status, Guid by, string? resolution, DateTimeOffset now)
    {
        Status = status;
        ResolvedBy = by;
        Resolution = resolution;
        ResolvedAt = now;
    }
}

/// <summary>
/// Lượt truy cập web gom theo giờ (UTC, tròn giờ) — xem khách vào web lúc nào. Trình duyệt tự báo khi bắt đầu 1 lượt truy cập
/// (lần đầu hoặc sau ≥ 30 phút không hoạt động). Không lưu IP, tài khoản hay cookie — chỉ đếm.
/// </summary>
public sealed class SiteVisitHourly
{
    public DateTimeOffset HourStart { get; set; }

    /// <summary>Số lượt truy cập (phiên) bắt đầu trong giờ.</summary>
    public int Visits { get; set; }

    /// <summary>Số trình duyệt vào lần đầu trong ngày (giờ VN) — cộng theo ngày = số người truy cập trong ngày.</summary>
    public int Visitors { get; set; }

    /// <summary>... trong đó vào web lần đầu tiên (trình duyệt chưa từng vào).</summary>
    public int NewVisitors { get; set; }
}

/// <summary>
/// Từ khoá tìm kiếm gom theo ngày giờ VN (mục 7.5, 8): top từ khoá và từ khoá không ra kết quả.
/// Không lưu ai tìm gì — chỉ đếm. Khoá gộp là dạng không dấu (TermKey); Term là cách gõ gần nhất để hiển thị.
/// </summary>
public sealed class SearchTermDaily
{
    public DateOnly Day { get; set; }
    public string TermKey { get; set; } = string.Empty;
    public string Term { get; set; } = string.Empty;
    public int Searches { get; set; }

    /// <summary>Lượt tìm chỉ bằng từ khoá (không kèm bộ lọc khác) mà không ra tin nào.</summary>
    public int ZeroResults { get; set; }
}

/// <summary>
/// Tìm kiếm đã lưu (mục 3.5): bộ lọc hiện tại + nhận thông báo khi có tin mới khớp (chuông + email gộp, tối đa 1 email/ngày).
/// Lưu cả URL trang web (để mở lại) và query của API (để job tìm tin mới khớp).
/// </summary>
public sealed class SavedSearch
{
    private SavedSearch() { }

    public SavedSearch(Guid userId, string name, string webUrl, string apiQuery, DateTimeOffset now)
    {
        UserId = userId;
        Name = name;
        WebUrl = webUrl;
        ApiQuery = apiQuery;
        Notify = true;
        CreatedAt = now;
        CheckedAt = now;
    }

    public long Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Name { get; set; } = string.Empty;
    public string WebUrl { get; private set; } = string.Empty;
    public string ApiQuery { get; private set; } = string.Empty;
    public bool Notify { get; set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Mốc đã báo tới: lần chạy sau chỉ báo tin hiển thị lần đầu sau mốc này.</summary>
    public DateTimeOffset CheckedAt { get; set; }
    public DateTimeOffset? LastNotifiedAt { get; set; }
}

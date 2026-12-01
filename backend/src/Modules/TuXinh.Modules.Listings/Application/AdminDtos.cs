using System.Text.Json;

namespace TuXinh.Modules.Listings.Application;

// DTO trang quản trị tin đăng (mục 7.2–7.4). Có email người bán — chỉ trả trong endpoint quản trị, không bao giờ cache.

public sealed record AdminImageDto(string Small, string Medium, string Large, int Width, int Height);

public sealed record AdminSellerDto(
    Guid Id,
    string DisplayName,
    string Username,
    string? Email,
    string Status,
    DateTimeOffset CreatedAt,
    bool EmailVerified,
    bool PhoneVerified,
    bool IsFoundingSeller,
    int Listings,
    int OpenReports);

public sealed record AttributeLabelDto(string Name, string Value);

public sealed record ModerationItem(
    long Seq,
    string Slug,
    string Title,
    string Description,
    decimal Price,
    bool IsNegotiable,
    string Status,
    string Category,
    string Place,
    IReadOnlyList<AttributeLabelDto> Attributes,
    IReadOnlyList<AdminImageDto> Images,
    IReadOnlyList<string> Flags,
    AdminSellerDto Seller,
    DateTimeOffset SubmittedAt,
    bool IsEdit,
    string? YoutubeId);

public sealed record ModerationQueue(IReadOnlyList<ModerationItem> Items, int Total);

public sealed record ModerationSummary(int Pending, int Suspended, int OpenReports, int OpenReportTargets);

/// <param name="Action">"approve" | "reject".</param>
/// <param name="ReasonCode">Mã lý do mẫu (moderation.reject_reasons) — bắt buộc khi từ chối, trừ khi có ghi chú.</param>
public sealed record DecisionRequest(IReadOnlyList<long> Seqs, string Action, string? ReasonCode, string? Note);

public sealed record DecisionResult(long Seq, bool Ok, string? Status, string? Error);

public sealed record RemoveListingRequest(string? ReasonCode, string? Note);

public sealed record AdminListingRow(
    long Seq,
    string Slug,
    string Title,
    decimal Price,
    string Status,
    string? StatusReason,
    string? HoldReason,
    string? CoverUrl,
    Guid SellerId,
    string SellerName,
    string SellerUsername,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int OpenReports);

public sealed record AdminListingPage(IReadOnlyList<AdminListingRow> Items, int Total, int Page, int PageSize);

public sealed record VersionDto(int Version, string Action, DateTimeOffset At, Guid ChangedBy, string? Category, IReadOnlyList<string> ImageUrls, JsonElement Snapshot);

public sealed record CommitmentDto(string CommitmentVersion, int ContentVersion, DateTimeOffset At, string? Ip, string? UserAgent);

public sealed record ReportItemDto(
    Guid Id,
    string Reason,
    string ReasonLabel,
    string? Note,
    string Status,
    DateTimeOffset CreatedAt,
    string ReporterName,
    string ReporterUsername,
    DateTimeOffset? ResolvedAt,
    string? Resolution,
    long? ListingSeq,
    string? ListingTitle);

public sealed record AdminListingDetail(
    ModerationItem Listing,
    string? StatusReason,
    string? HoldReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset BumpedAt,
    int Views,
    int Favorites,
    int Contacts,
    int Bumps,
    IReadOnlyList<VersionDto> Versions,
    IReadOnlyList<CommitmentDto> Commitments,
    IReadOnlyList<ReportItemDto> Reports);

/// <summary>Báo cáo gộp theo tin hoặc theo người bán (mục 7.4).</summary>
public sealed record ReportGroup(
    string TargetType,
    long? ListingSeq,
    string? ListingSlug,
    string? ListingTitle,
    string? ListingStatus,
    string? CoverUrl,
    AdminSellerDto Seller,
    int Count,
    int Reporters,
    IReadOnlyDictionary<string, int> Reasons,
    DateTimeOffset FirstAt,
    DateTimeOffset LastAt);

/// <param name="Outcome">"dismiss" (không vi phạm) | "uphold" (vi phạm — đã xử lý).</param>
/// <param name="RemoveListing">Báo cáo tin + uphold: gỡ luôn tin (bắt buộc lý do).</param>
public sealed record ResolveReportsRequest(long? ListingSeq, Guid? SellerId, string Outcome, bool RemoveListing, string? ReasonCode, string? Note);

public sealed record KeywordDto(Guid Id, string Phrase, string Normalized, string Severity, string? Note, DateTimeOffset CreatedAt);

public sealed record AddKeywordRequest(string Phrase, string Severity, string? Note);

public sealed record UpdateKeywordRequest(string Severity, string? Note);

public sealed record TestKeywordsRequest(string Text);

public sealed record KeywordHitDto(string Phrase, string Severity);

public sealed record TestKeywordsResult(IReadOnlyList<KeywordHitDto> Hits, bool HasContactInfo);

public sealed record HomePinDto(long Seq, string Slug, string Title, string Status, string? CoverUrl, int SortOrder, DateTimeOffset PinnedUntil);

public sealed record PinRequest(long Seq, int Days, int SortOrder);

public sealed record ReasonTemplatesDto(IReadOnlyList<Persistence.Settings.ReasonTemplate> Reject, IReadOnlyList<ReportReasonDto> Report);

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;

namespace TuXinh.Modules.Listings.Application;

public sealed record ReportRequest(string Reason, string? Note);

public sealed record ReportReasonDto(string Code, string Label);

/// <summary>
/// Báo cáo vi phạm (mục 4.7): nút trên mỗi tin và trang người bán. Phải đăng nhập (người báo cáo nhận kết quả,
/// và để một người không tự "bơm" nhiều báo cáo). Đủ số người khác nhau báo cáo một tin → tin tự tạm ẩn chờ xử lý.
/// </summary>
internal sealed class ReportService(
    AppDbContext db,
    ISellerDirectory sellers,
    IAccountNotifier notifier,
    IAppSettings settings,
    TimeProvider clock,
    ILogger<ReportService> logger)
{
    private const int MaxReportsPerDay = 20;

    private static readonly ListingStatus[] Reportable =
        [ListingStatus.Active, ListingStatus.Sold, ListingStatus.Expired, ListingStatus.Suspended];

    public static IReadOnlyList<ReportReasonDto> Reasons() =>
        ReportReasons.Labels.Select(r => new ReportReasonDto(r.Key, r.Value)).ToList();

    public async Task<IResult> ReportListingAsync(Guid reporterId, long seq, ReportRequest body, string? ip, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().FirstOrDefaultAsync(l => l.Seq == seq && Reportable.Contains(l.Status), ct);
        if (listing is null)
        {
            return TypedResults.NotFound();
        }

        if (listing.SellerId == reporterId)
        {
            return Problem(StatusCodes.Status409Conflict, "Bạn không thể báo cáo tin của chính mình.", "own_listing");
        }

        if (await ValidateAsync(reporterId, body, ct) is { } invalid)
        {
            return invalid;
        }

        if (await db.Set<ListingReport>().AnyAsync(r => r.ReporterId == reporterId && r.ListingId == listing.Id && r.Status == ReportStatus.Open, ct))
        {
            return AlreadyReported();
        }

        var now = clock.GetUtcNow();
        db.Add(new ListingReport(listing.Id, listing.SellerId, reporterId, body.Reason, Clean(body.Note), now, ip));
        if (!await TrySaveAsync(ct))
        {
            return AlreadyReported();
        }

        // Tự tạm ẩn khi đủ số NGƯỜI KHÁC NHAU đang báo cáo (mục 4.7). Một người báo cáo nhiều lần không tính thêm.
        var threshold = await settings.GetAsync(SettingKeys.ReportAutoHideThreshold, 3, ct);
        if (threshold > 0 && listing.Status == ListingStatus.Active)
        {
            var reporters = await db.Set<ListingReport>()
                .Where(r => r.ListingId == listing.Id && r.Status == ReportStatus.Open)
                .Select(r => r.ReporterId).Distinct().CountAsync(ct);
            if (reporters >= threshold && listing.Suspend(now, HoldReasons.Reports))
            {
                await db.SaveChangesAsync(ct);
                logger.LogWarning("Listing {Seq} auto-suspended after {Count} reports", listing.Seq, reporters);
                await notifier.NotifyAsync(listing.SellerId, NoticeCategories.ListingStatus,
                    $"Tin “{listing.Title}” đang tạm ẩn để kiểm tra",
                    $"Tin “{listing.Title}” nhận được nhiều báo cáo vi phạm nên tạm ẩn trong lúc chúng tôi kiểm tra. " +
                    "Nếu tin không vi phạm, tin sẽ hiển thị lại sau khi xử lý xong.",
                    "/tin-cua-toi?tab=hidden", ct);
            }
        }

        return Accepted();
    }

    public async Task<IResult> ReportSellerAsync(Guid reporterId, string username, ReportRequest body, string? ip, CancellationToken ct)
    {
        var seller = await sellers.GetByUsernameAsync(username.ToLowerInvariant(), ct);
        if (seller is null)
        {
            return TypedResults.NotFound();
        }

        if (seller.Id == reporterId)
        {
            return Problem(StatusCodes.Status409Conflict, "Bạn không thể báo cáo chính mình.", "own_account");
        }

        if (await ValidateAsync(reporterId, body, ct) is { } invalid)
        {
            return invalid;
        }

        if (await db.Set<ListingReport>().AnyAsync(r => r.ReporterId == reporterId && r.ListingId == null && r.SellerId == seller.Id && r.Status == ReportStatus.Open, ct))
        {
            return AlreadyReported();
        }

        db.Add(new ListingReport(null, seller.Id, reporterId, body.Reason, Clean(body.Note), clock.GetUtcNow(), ip));
        return await TrySaveAsync(ct) ? Accepted() : AlreadyReported();
    }

    private async Task<IResult?> ValidateAsync(Guid reporterId, ReportRequest body, CancellationToken ct)
    {
        if (body.Reason is null || !ReportReasons.Labels.ContainsKey(body.Reason))
        {
            return Invalid("reason", "Chọn lý do báo cáo.");
        }

        var note = Clean(body.Note);
        if (note is { Length: > 500 })
        {
            return Invalid("note", "Mô tả tối đa 500 ký tự.");
        }

        if (body.Reason == "other" && note is not { Length: >= 5 })
        {
            return Invalid("note", "Mô tả ngắn vấn đề bạn gặp (tối thiểu 5 ký tự).");
        }

        var since = clock.GetUtcNow().AddDays(-1);
        if (await db.Set<ListingReport>().CountAsync(r => r.ReporterId == reporterId && r.CreatedAt > since, ct) >= MaxReportsPerDay)
        {
            return Problem(StatusCodes.Status429TooManyRequests, "Bạn đã gửi nhiều báo cáo trong 24 giờ qua. Vui lòng thử lại sau.", "report_quota");
        }

        return null;
    }

    private async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return false; // bấm gửi 2 lần cùng lúc
        }
    }

    private static string? Clean(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : SellerListingsService.CleanText(note);

    private static IResult Accepted() =>
        TypedResults.Ok(new { message = "Cảm ơn bạn đã báo cáo. Chúng tôi sẽ kiểm tra và thông báo kết quả qua email." });

    private static IResult AlreadyReported() =>
        Problem(StatusCodes.Status409Conflict, "Bạn đã báo cáo mục này. Chúng tôi đang xử lý và sẽ thông báo kết quả.", "already_reported");

    private static IResult Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult Problem(int status, string title, string code) =>
        TypedResults.Problem(title: title, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });
}

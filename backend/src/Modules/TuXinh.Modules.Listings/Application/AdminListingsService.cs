using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Admin;

namespace TuXinh.Modules.Listings.Application;

/// <summary>
/// Trang quản trị tin đăng (mục 7.2–7.4): hàng chờ duyệt, duyệt / từ chối hàng loạt, gỡ / khôi phục, lịch sử tin,
/// báo cáo vi phạm gộp theo tin / người bán, từ khoá cấm, ghim tin trang chủ. Mọi thao tác ghi nhật ký quản trị.
/// </summary>
internal sealed class AdminListingsService(
    AppDbContext db,
    ICatalogReader catalog,
    IUserLookup users,
    IAccountNotifier notifier,
    IAdminAuditLog adminAudit,
    IAppSettings settings,
    ContentScreening screening,
    ListingCardFactory cards,
    TimeProvider clock)
{
    private const int QueuePageSize = 30;
    private const int MaxBatch = 100;
    private const int SearchPageSize = 50;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ---------------------------------------------------------------- Tổng quan + hàng chờ duyệt

    public async Task<ModerationSummary> GetSummaryAsync(CancellationToken ct)
    {
        var pending = await db.Set<Listing>().CountAsync(l => l.Status == ListingStatus.Pending, ct);
        var suspended = await db.Set<Listing>().CountAsync(l => l.Status == ListingStatus.Suspended, ct);
        var open = db.Set<ListingReport>().Where(r => r.Status == ReportStatus.Open);
        var openCount = await open.CountAsync(ct);
        var targets = await open.Select(r => new { r.ListingId, r.SellerId }).Distinct().CountAsync(ct);
        return new ModerationSummary(pending, suspended, openCount, targets);
    }

    public async Task<ReasonTemplatesDto> GetReasonsAsync(CancellationToken ct) =>
        new(await RejectTemplatesAsync(ct), ReportService.Reasons());

    /// <summary>Tin chờ duyệt, cũ trước (gửi trước được duyệt trước). <paramref name="flag"/>: chỉ tin dính một quy tắc.</summary>
    public async Task<ModerationQueue> GetQueueAsync(string? flag, CancellationToken ct)
    {
        var query = db.Set<Listing>().AsNoTracking().Where(l => l.Status == ListingStatus.Pending);
        if (!string.IsNullOrEmpty(flag))
        {
            query = flag == "keyword"
                ? query.Where(l => l.ReviewFlags.Any(f => f.StartsWith(ReviewFlagCodes.KeywordPrefix)))
                : query.Where(l => l.ReviewFlags.Contains(flag));
        }

        var total = await query.CountAsync(ct);
        var listings = await query.Include(l => l.Images).OrderBy(l => l.UpdatedAt).ThenBy(l => l.Seq).Take(QueuePageSize).ToListAsync(ct);
        return new ModerationQueue(await ToItemsAsync(listings, ct), total);
    }

    /// <summary>Duyệt / từ chối nhiều tin một lần (mục 7.3). Mỗi tin xử lý riêng: tin đã được người khác xử lý thì báo lỗi tin đó, tin khác vẫn chạy.</summary>
    public async Task<IResult> DecideAsync(DecisionRequest body, CancellationToken ct)
    {
        var seqs = (body.Seqs ?? []).Distinct().ToList();
        if (seqs.Count is 0 or > MaxBatch)
        {
            return Invalid("seqs", $"Chọn từ 1 đến {MaxBatch} tin.");
        }

        if (body.Action is not ("approve" or "reject"))
        {
            return Invalid("action", "Thao tác không hợp lệ.");
        }

        string? reason = null;
        if (body.Action == "reject")
        {
            reason = await BuildReasonAsync(body.ReasonCode, body.Note, ct);
            if (reason is null)
            {
                return Invalid("reasonCode", "Chọn lý do từ chối (hoặc nhập ghi chú) — người bán sẽ thấy lý do này.");
            }
        }

        var now = clock.GetUtcNow();
        var expireDays = await settings.GetAsync(SettingKeys.ExpireDays, 30, ct);
        var listings = await db.Set<Listing>().Where(l => seqs.Contains(l.Seq)).ToListAsync(ct);
        var results = new List<DecisionResult>();
        var notices = new List<(Guid Seller, string Subject, string Message)>();
        foreach (var seq in seqs)
        {
            var listing = listings.FirstOrDefault(l => l.Seq == seq);
            if (listing is null || listing.Status != ListingStatus.Pending)
            {
                results.Add(new DecisionResult(seq, false, listing?.Status.ToString(), "Tin không còn ở trạng thái chờ duyệt."));
                continue;
            }

            var flags = listing.ReviewFlags.ToList();
            if (body.Action == "approve")
            {
                listing.Approve(now, expireDays);
                adminAudit.Record("listing.approve", "listing", seq.ToString(System.Globalization.CultureInfo.InvariantCulture), new { status = "Pending", flags }, new { status = listing.Status.ToString() });
                notices.Add((listing.SellerId, $"Tin “{listing.Title}” đã được duyệt",
                    $"Tin “{listing.Title}” đã được duyệt và đang hiển thị trên Tủ Xinh."));
            }
            else
            {
                listing.Reject(now, reason!);
                adminAudit.Record("listing.reject", "listing", seq.ToString(System.Globalization.CultureInfo.InvariantCulture), new { status = "Pending", flags }, new { status = listing.Status.ToString() }, reason);
                notices.Add((listing.SellerId, $"Tin “{listing.Title}” chưa được duyệt",
                    $"Tin “{listing.Title}” chưa được duyệt.\nLý do: {reason}\nBạn có thể sửa tin theo lý do trên rồi gửi lại trong mục Tin của tôi."));
            }

            results.Add(new DecisionResult(seq, true, listing.Status.ToString(), null));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problem(StatusCodes.Status409Conflict, "Có tin vừa được người khác xử lý. Tải lại hàng chờ rồi thử lại.", "conflict");
        }

        foreach (var (seller, subject, message) in notices)
        {
            await notifier.NotifyAsync(seller, NoticeCategories.ListingStatus, subject, message, "/tin-cua-toi", ct);
        }

        return TypedResults.Ok(results);
    }

    // ---------------------------------------------------------------- Tìm tin + chi tiết + gỡ / khôi phục

    public async Task<AdminListingPage> SearchAsync(string? q, string? status, string? seller, int page, CancellationToken ct)
    {
        var query = db.Set<Listing>().AsNoTracking();
        q = q?.Trim();
        if (!string.IsNullOrEmpty(q) && q.Length <= 120)
        {
            if (long.TryParse(q.TrimStart('#'), out var seq))
            {
                query = query.Where(l => l.Seq == seq);
            }
            else
            {
                var pattern = $"%{TuXinh.SharedKernel.Text.VietnameseText.Normalize(q).Replace("%", "\\%").Replace("_", "\\_")}%";
                query = query.Where(l => EF.Functions.ILike(l.SearchText, pattern));
            }
        }

        if (Enum.TryParse<ListingStatus>(status, ignoreCase: true, out var st))
        {
            query = query.Where(l => l.Status == st);
        }

        if (!string.IsNullOrWhiteSpace(seller))
        {
            var ids = Guid.TryParse(seller, out var sellerId) ? [sellerId] : await users.FindIdsAsync(seller, 20, ct);
            query = query.Where(l => ids.Contains(l.SellerId));
        }

        page = Math.Max(1, page);
        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(l => l.UpdatedAt)
            .Skip((page - 1) * SearchPageSize)
            .Take(SearchPageSize)
            .Select(l => new
            {
                l.Id, l.Seq, l.Slug, l.Title, l.Price, l.Status, l.StatusReason, l.HoldReason, l.SellerId, l.CreatedAt, l.UpdatedAt,
                Cover = l.Images.OrderBy(i => i.SortOrder).Select(i => i.StorageKey).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var listingIds = rows.Select(r => r.Id).ToList();
        var reports = await db.Set<ListingReport>()
            .Where(r => r.ListingId != null && listingIds.Contains(r.ListingId.Value) && r.Status == ReportStatus.Open)
            .GroupBy(r => r.ListingId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var sellers = await users.GetManyAsync(rows.Select(r => r.SellerId).Distinct().ToList(), ct);

        var items = rows.Select(r =>
        {
            var s = sellers.GetValueOrDefault(r.SellerId);
            return new AdminListingRow(r.Seq, r.Slug, r.Title, r.Price, r.Status.ToString(), r.StatusReason, r.HoldReason,
                r.Cover is null ? null : cards.ImageUrl(r.Cover, "sm"), r.SellerId, s?.DisplayName ?? "?", s?.Username ?? "?",
                r.CreatedAt, r.UpdatedAt, reports.GetValueOrDefault(r.Id));
        }).ToList();
        return new AdminListingPage(items, total, page, SearchPageSize);
    }

    /// <summary>Chi tiết tin cho quản trị: mọi phiên bản (mục 4.6), bằng chứng cam kết (4.5), báo cáo liên quan.</summary>
    public async Task<AdminListingDetail?> GetDetailAsync(long seq, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().AsNoTracking().Include(l => l.Images).FirstOrDefaultAsync(l => l.Seq == seq, ct);
        if (listing is null)
        {
            return null;
        }

        var item = (await ToItemsAsync([listing], ct))[0];
        var versionRows = await db.Set<ListingVersion>().AsNoTracking()
            .Where(v => v.ListingId == listing.Id).OrderByDescending(v => v.Version).ToListAsync(ct);
        var versions = new List<VersionDto>();
        foreach (var v in versionRows)
        {
            var snapshot = JsonDocument.Parse(v.Snapshot).RootElement.Clone();
            string? categoryName = null;
            if (snapshot.TryGetProperty("categoryId", out var c) && c.TryGetGuid(out var categoryId))
            {
                categoryName = (await catalog.GetCategoryAsync(categoryId, ct))?.Category.Name;
            }

            var images = snapshot.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array
                ? imgs.EnumerateArray().Select(i => i.GetString()).OfType<string>().Select(k => cards.ImageUrl(k, "sm")).ToList()
                : [];
            versions.Add(new VersionDto(v.Version, v.Action, v.CreatedAt, v.ChangedBy, categoryName, images, snapshot));
        }

        var commitments = await db.Set<ListingCommitment>().AsNoTracking()
            .Where(x => x.ListingId == listing.Id).OrderByDescending(x => x.At)
            .Select(x => new CommitmentDto(x.CommitmentVersion, x.ContentVersion, x.At, x.Ip, x.UserAgent))
            .ToListAsync(ct);
        var bumps = await db.Set<ListingBump>().CountAsync(b => b.ListingId == listing.Id, ct);
        var reports = await LoadReportsAsync(db.Set<ListingReport>().Where(r => r.ListingId == listing.Id), ct);

        return new AdminListingDetail(item, listing.StatusReason, listing.HoldReason, listing.CreatedAt, listing.PublishedAt, listing.ExpiresAt,
            listing.BumpedAt, listing.ViewCount, listing.FavoriteCount, listing.ContactCount, bumps, versions, commitments, reports);
    }

    /// <summary>Gỡ tin (mục 7.4): bắt buộc lý do, người bán nhận thông báo; báo cáo đang mở của tin được đánh dấu "vi phạm".</summary>
    public async Task<IResult> RemoveAsync(Guid actorId, long seq, RemoveListingRequest body, CancellationToken ct)
    {
        var reason = await BuildReasonAsync(body.ReasonCode, body.Note, ct);
        if (reason is null)
        {
            return Invalid("reasonCode", "Gỡ tin bắt buộc chọn lý do.");
        }

        var listing = await db.Set<Listing>().FirstOrDefaultAsync(l => l.Seq == seq, ct);
        if (listing is null)
        {
            return TypedResults.NotFound();
        }

        var before = listing.Status.ToString();
        try
        {
            listing.Remove(clock.GetUtcNow(), reason);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(StatusCodes.Status409Conflict, ex.Message, "invalid_status");
        }

        adminAudit.Record("listing.remove", "listing", Id(seq), new { status = before }, new { status = listing.Status.ToString() }, reason);
        var reporters = await ResolveOpenReportsAsync(r => r.ListingId == listing.Id, ReportStatus.Upheld, actorId, $"Đã gỡ tin: {reason}", ct);
        await db.SaveChangesAsync(ct);

        await notifier.NotifyAsync(listing.SellerId, NoticeCategories.ListingStatus, $"Tin “{listing.Title}” đã bị gỡ",
            $"Tin “{listing.Title}” đã bị gỡ do vi phạm quy chế.\nLý do: {reason}\nNếu bạn cho rằng đây là nhầm lẫn, hãy trả lời email này.", "/tin-cua-toi", ct);
        await NotifyReportersAsync(reporters, listing.Title, upheld: true, ct);
        return TypedResults.Ok(new { status = listing.Status.ToString() });
    }

    /// <summary>Hiện lại tin đang tạm ẩn / gỡ nhầm. Báo cáo đang mở của tin coi như "không vi phạm".</summary>
    public async Task<IResult> RestoreAsync(Guid actorId, long seq, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().FirstOrDefaultAsync(l => l.Seq == seq, ct);
        if (listing is null)
        {
            return TypedResults.NotFound();
        }

        if (listing.HoldReason == HoldReasons.SellerLocked)
        {
            return Problem(StatusCodes.Status409Conflict, "Tin đang ẩn vì tài khoản người bán bị khoá. Mở khoá tài khoản để tin hiện lại.", "seller_locked");
        }

        var before = new { status = listing.Status.ToString(), listing.StatusReason, listing.HoldReason };
        try
        {
            listing.Restore(clock.GetUtcNow());
        }
        catch (InvalidOperationException ex)
        {
            return Problem(StatusCodes.Status409Conflict, ex.Message, "invalid_status");
        }

        adminAudit.Record("listing.restore", "listing", Id(seq), before, new { status = listing.Status.ToString() });
        var reporters = await ResolveOpenReportsAsync(r => r.ListingId == listing.Id, ReportStatus.Dismissed, actorId, "Đã kiểm tra, tin được hiển thị lại", ct);
        await db.SaveChangesAsync(ct);

        await notifier.NotifyAsync(listing.SellerId, NoticeCategories.ListingStatus, $"Tin “{listing.Title}” đã hiển thị lại",
            $"Tin “{listing.Title}” đã được kiểm tra và hiển thị lại.", "/tin-cua-toi", ct);
        await NotifyReportersAsync(reporters, listing.Title, upheld: false, ct);
        return TypedResults.Ok(new { status = listing.Status.ToString() });
    }

    // ---------------------------------------------------------------- Báo cáo vi phạm (mục 7.4)

    public async Task<IReadOnlyList<ReportGroup>> GetReportGroupsAsync(string? status, CancellationToken ct)
    {
        var open = status != "resolved";
        var since = clock.GetUtcNow().AddDays(-30);
        var source = open
            ? db.Set<ListingReport>().Where(r => r.Status == ReportStatus.Open)
            : db.Set<ListingReport>().Where(r => r.Status != ReportStatus.Open && r.ResolvedAt > since);

        var raw = await source.AsNoTracking()
            .Select(r => new { r.ListingId, r.SellerId, r.ReporterId, r.Reason, r.CreatedAt })
            .Take(5000)
            .ToListAsync(ct);
        var groups = raw
            .GroupBy(r => (r.ListingId, r.SellerId))
            .Select(g => new
            {
                g.Key.ListingId,
                g.Key.SellerId,
                Count = g.Count(),
                Reporters = g.Select(x => x.ReporterId).Distinct().Count(),
                Reasons = g.GroupBy(x => x.Reason).ToDictionary(x => x.Key, x => x.Count()),
                FirstAt = g.Min(x => x.CreatedAt),
                LastAt = g.Max(x => x.CreatedAt),
            })
            // Nhiều người báo cáo nhất lên trước; bằng nhau thì chờ lâu nhất lên trước.
            .OrderByDescending(g => g.Reporters).ThenBy(g => g.FirstAt)
            .Take(100)
            .ToList();

        var listingIds = groups.Where(g => g.ListingId is not null).Select(g => g.ListingId!.Value).ToList();
        var listings = await db.Set<Listing>().AsNoTracking()
            .Where(l => listingIds.Contains(l.Id))
            .Select(l => new { l.Id, l.Seq, l.Slug, l.Title, l.Status, Cover = l.Images.OrderBy(i => i.SortOrder).Select(i => i.StorageKey).FirstOrDefault() })
            .ToDictionaryAsync(l => l.Id, ct);
        var sellers = await SellersAsync(groups.Select(g => g.SellerId).Distinct().ToList(), ct);

        return groups.Select(g =>
        {
            var l = g.ListingId is { } id ? listings.GetValueOrDefault(id) : null;
            return new ReportGroup(g.ListingId is null ? "seller" : "listing", l?.Seq, l?.Slug, l?.Title, l?.Status.ToString(),
                l?.Cover is null ? null : cards.ImageUrl(l.Cover, "sm"),
                sellers[g.SellerId], g.Count, g.Reporters, g.Reasons, g.FirstAt, g.LastAt);
        }).ToList();
    }

    /// <summary>Báo cáo chi tiết của một tin (listingSeq) hoặc một người bán (sellerId: cả báo cáo trang shop lẫn báo cáo các tin của họ).</summary>
    public async Task<IReadOnlyList<ReportItemDto>> GetReportsAsync(long? listingSeq, Guid? sellerId, CancellationToken ct)
    {
        IQueryable<ListingReport> query;
        if (listingSeq is { } seq)
        {
            var listingId = await db.Set<Listing>().Where(l => l.Seq == seq).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);
            query = db.Set<ListingReport>().Where(r => r.ListingId == listingId);
        }
        else if (sellerId is { } id)
        {
            query = db.Set<ListingReport>().Where(r => r.SellerId == id);
        }
        else
        {
            return [];
        }

        return await LoadReportsAsync(query, ct);
    }

    public async Task<IResult> ResolveReportsAsync(Guid actorId, ResolveReportsRequest body, CancellationToken ct)
    {
        if (body.Outcome is not ("dismiss" or "uphold"))
        {
            return Invalid("outcome", "Chọn kết quả xử lý.");
        }

        var note = string.IsNullOrWhiteSpace(body.Note) ? null : SellerListingsService.CleanText(body.Note);
        if (note is { Length: > 500 })
        {
            return Invalid("note", "Ghi chú tối đa 500 ký tự.");
        }

        var upheld = body.Outcome == "uphold";
        var now = clock.GetUtcNow();
        if (body.ListingSeq is { } seq)
        {
            var listing = await db.Set<Listing>().FirstOrDefaultAsync(l => l.Seq == seq, ct);
            if (listing is null)
            {
                return TypedResults.NotFound();
            }

            string? removeReason = null;
            if (upheld && body.RemoveListing)
            {
                removeReason = await BuildReasonAsync(body.ReasonCode, body.Note, ct);
                if (removeReason is null)
                {
                    return Invalid("reasonCode", "Gỡ tin bắt buộc chọn lý do.");
                }

                if (listing.Status is not (ListingStatus.Removed or ListingStatus.Deleted))
                {
                    listing.Remove(now, removeReason);
                }
            }
            else if (listing is { Status: ListingStatus.Suspended, HoldReason: HoldReasons.Reports })
            {
                listing.Restore(now); // không gỡ thì tin hiện lại
            }

            var resolution = removeReason is not null ? $"Đã gỡ tin: {removeReason}" : upheld ? note ?? "Đã nhắc nhở người bán" : note ?? "Không phát hiện vi phạm";
            var reporters = await ResolveOpenReportsAsync(r => r.ListingId == listing.Id, upheld ? ReportStatus.Upheld : ReportStatus.Dismissed, actorId, resolution, ct);
            if (reporters.Count == 0)
            {
                return Problem(StatusCodes.Status409Conflict, "Không còn báo cáo nào đang mở cho tin này.", "nothing_open");
            }

            adminAudit.Record("report.resolve", "listing", Id(seq), new { open = reporters.Count }, new { body.Outcome, listingStatus = listing.Status.ToString() }, resolution);
            await db.SaveChangesAsync(ct);
            if (removeReason is not null)
            {
                await notifier.NotifyAsync(listing.SellerId, NoticeCategories.ListingStatus, $"Tin “{listing.Title}” đã bị gỡ",
                    $"Tin “{listing.Title}” đã bị gỡ sau khi kiểm tra báo cáo vi phạm.\nLý do: {removeReason}", "/tin-cua-toi", ct);
            }

            await NotifyReportersAsync(reporters, listing.Title, upheld, ct);
            return TypedResults.Ok(new { resolved = reporters.Count, listingStatus = listing.Status.ToString() });
        }

        if (body.SellerId is { } sellerId)
        {
            var resolution = note ?? (upheld ? "Đã xử lý tài khoản người bán" : "Không phát hiện vi phạm");
            var reporters = await ResolveOpenReportsAsync(r => r.ListingId == null && r.SellerId == sellerId,
                upheld ? ReportStatus.Upheld : ReportStatus.Dismissed, actorId, resolution, ct);
            if (reporters.Count == 0)
            {
                return Problem(StatusCodes.Status409Conflict, "Không còn báo cáo nào đang mở cho người bán này.", "nothing_open");
            }

            adminAudit.Record("report.resolve", "user", sellerId.ToString(), new { open = reporters.Count }, new { body.Outcome }, resolution);
            await db.SaveChangesAsync(ct);
            var name = (await users.GetManyAsync([sellerId], ct)).GetValueOrDefault(sellerId)?.DisplayName ?? "người bán";
            await NotifyReportersAsync(reporters, $"người bán {name}", upheld, ct, isSeller: true);
            return TypedResults.Ok(new { resolved = reporters.Count });
        }

        return Invalid("listingSeq", "Thiếu tin hoặc người bán cần xử lý.");
    }

    // ---------------------------------------------------------------- Từ khoá cấm

    public async Task<IReadOnlyList<KeywordDto>> GetKeywordsAsync(CancellationToken ct) =>
        await db.Set<BannedKeyword>().AsNoTracking().OrderBy(k => k.Normalized)
            .Select(k => new KeywordDto(k.Id, k.Phrase, k.Normalized, k.Severity, k.Note, k.CreatedAt))
            .ToListAsync(ct);

    public async Task<IResult> AddKeywordAsync(Guid actorId, AddKeywordRequest body, CancellationToken ct)
    {
        var phrase = body.Phrase?.Trim() ?? string.Empty;
        var normalized = KeywordMatcher.NormalizeKeyword(phrase);
        if (phrase.Length > 100 || normalized.Length < 2)
        {
            return Invalid("phrase", "Từ khoá từ 2 đến 100 ký tự.");
        }

        if (body.Severity is not (KeywordSeverity.Block or KeywordSeverity.Review))
        {
            return Invalid("severity", "Chọn mức: chặn hẳn hoặc chỉ cảnh báo.");
        }

        if (await db.Set<BannedKeyword>().AnyAsync(k => k.Normalized == normalized, ct))
        {
            return Invalid("phrase", $"Đã có từ khoá “{normalized}” (không dấu).");
        }

        var keyword = new BannedKeyword(phrase, normalized, body.Severity, Trim(body.Note, 200), actorId, clock.GetUtcNow());
        db.Add(keyword);
        adminAudit.Record("keyword.add", "keyword", keyword.Id.ToString(), null, new { phrase, body.Severity, body.Note });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Invalid("phrase", $"Đã có từ khoá “{normalized}”.");
        }

        screening.InvalidateKeywords();
        return TypedResults.Ok(new KeywordDto(keyword.Id, keyword.Phrase, keyword.Normalized, keyword.Severity, keyword.Note, keyword.CreatedAt));
    }

    public async Task<IResult> UpdateKeywordAsync(Guid id, UpdateKeywordRequest body, CancellationToken ct)
    {
        if (body.Severity is not (KeywordSeverity.Block or KeywordSeverity.Review))
        {
            return Invalid("severity", "Chọn mức: chặn hẳn hoặc chỉ cảnh báo.");
        }

        var keyword = await db.Set<BannedKeyword>().FirstOrDefaultAsync(k => k.Id == id, ct);
        if (keyword is null)
        {
            return TypedResults.NotFound();
        }

        adminAudit.Record("keyword.update", "keyword", id.ToString(), new { keyword.Severity, keyword.Note }, new { body.Severity, body.Note });
        keyword.Severity = body.Severity;
        keyword.Note = Trim(body.Note, 200);
        await db.SaveChangesAsync(ct);
        screening.InvalidateKeywords();
        return TypedResults.NoContent();
    }

    public async Task<IResult> DeleteKeywordAsync(Guid id, CancellationToken ct)
    {
        var keyword = await db.Set<BannedKeyword>().FirstOrDefaultAsync(k => k.Id == id, ct);
        if (keyword is null)
        {
            return TypedResults.NotFound();
        }

        db.Remove(keyword);
        adminAudit.Record("keyword.delete", "keyword", id.ToString(), new { keyword.Phrase, keyword.Severity }, null);
        await db.SaveChangesAsync(ct);
        screening.InvalidateKeywords();
        return TypedResults.NoContent();
    }

    public async Task<TestKeywordsResult> TestKeywordsAsync(TestKeywordsRequest body, CancellationToken ct)
    {
        var text = body.Text is { Length: > 5000 } t ? t[..5000] : body.Text ?? string.Empty;
        var hits = await screening.TestAsync(text, ct);
        return new TestKeywordsResult(hits.Select(h => new KeywordHitDto(h.Phrase, h.Severity)).ToList(), ContentScreening.HasContactInfo(text));
    }

    // ---------------------------------------------------------------- Ghim tin trang chủ (biên tập, mục 7.1)

    public async Task<IReadOnlyList<HomePinDto>> GetPinsAsync(CancellationToken ct)
    {
        var rows = await db.Set<HomePin>().AsNoTracking()
            .Join(db.Set<Listing>(), p => p.ListingId, l => l.Id, (p, l) => new
            {
                l.Seq, l.Slug, l.Title, l.Status, p.SortOrder, p.PinnedUntil,
                Cover = l.Images.OrderBy(i => i.SortOrder).Select(i => i.StorageKey).FirstOrDefault(),
            })
            .OrderBy(x => x.SortOrder)
            .ToListAsync(ct);
        return rows.Select(r => new HomePinDto(r.Seq, r.Slug, r.Title, r.Status.ToString(), r.Cover is null ? null : cards.ImageUrl(r.Cover, "sm"), r.SortOrder, r.PinnedUntil)).ToList();
    }

    public async Task<IResult> PinAsync(Guid actorId, PinRequest body, CancellationToken ct)
    {
        if (body.Days is < 1 or > 30)
        {
            return Invalid("days", "Ghim từ 1 đến 30 ngày.");
        }

        var listing = await db.Set<Listing>().FirstOrDefaultAsync(l => l.Seq == body.Seq, ct);
        if (listing is null || listing.Status != ListingStatus.Active)
        {
            return Invalid("seq", "Chỉ ghim được tin đang hiển thị.");
        }

        var until = clock.GetUtcNow().AddDays(body.Days);
        var pin = await db.Set<HomePin>().FirstOrDefaultAsync(p => p.ListingId == listing.Id, ct);
        var before = pin is null ? null : new { pin.SortOrder, pin.PinnedUntil };
        if (pin is null)
        {
            db.Add(new HomePin { ListingId = listing.Id, SortOrder = body.SortOrder, PinnedUntil = until, PinnedBy = actorId });
        }
        else
        {
            pin.SortOrder = body.SortOrder;
            pin.PinnedUntil = until;
            pin.PinnedBy = actorId;
        }

        adminAudit.Record("home.pin", "listing", Id(body.Seq), before, new { body.SortOrder, PinnedUntil = until });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    public async Task<IResult> UnpinAsync(long seq, CancellationToken ct)
    {
        var deleted = await db.Set<HomePin>()
            .Where(p => db.Set<Listing>().Any(l => l.Id == p.ListingId && l.Seq == seq))
            .ExecuteDeleteAsync(ct);
        if (deleted > 0)
        {
            adminAudit.Record("home.unpin", "listing", Id(seq));
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.NoContent();
    }

    // ---------------------------------------------------------------- Tiện ích

    private async Task<List<ModerationItem>> ToItemsAsync(IReadOnlyList<Listing> listings, CancellationToken ct)
    {
        var sellers = await SellersAsync(listings.Select(l => l.SellerId).Distinct().ToList(), ct);
        var provinces = (await catalog.GetProvincesAsync(ct)).ToDictionary(p => p.Code, p => p.Name);
        var wards = await catalog.GetWardsByCodesAsync(listings.Select(l => l.WardCode).OfType<string>().Distinct().ToList(), ct);
        var attributeLookup = await catalog.GetAttributeLookupAsync(ct);
        var ids = listings.Select(l => l.Id).ToList();
        var edited = await db.Set<ListingVersion>().Where(v => ids.Contains(v.ListingId) && v.Version > 1)
            .Select(v => v.ListingId).Distinct().ToListAsync(ct);

        var items = new List<ModerationItem>(listings.Count);
        foreach (var l in listings)
        {
            var category = await catalog.GetCategoryAsync(l.CategoryId, ct);
            var place = string.Join(", ", new[] { l.WardCode is null ? null : wards.GetValueOrDefault(l.WardCode)?.Name, provinces.GetValueOrDefault(l.ProvinceCode) }.OfType<string>());
            items.Add(new ModerationItem(
                l.Seq, l.Slug, l.Title, l.Description, l.Price, l.IsNegotiable, l.Status.ToString(),
                category is null ? "?" : string.Join(" › ", category.Breadcrumb.Select(b => b.Name)),
                place,
                LabelAttributes(l.Attributes, attributeLookup),
                l.Images.OrderBy(i => i.SortOrder)
                    .Select(i => new AdminImageDto(cards.ImageUrl(i.StorageKey, "sm"), cards.ImageUrl(i.StorageKey, "md"), cards.ImageUrl(i.StorageKey, "lg"), i.Width, i.Height))
                    .ToList(),
                l.ReviewFlags,
                sellers[l.SellerId],
                l.UpdatedAt,
                edited.Contains(l.Id),
                l.YoutubeId));
        }

        return items;
    }

    private static List<AttributeLabelDto> LabelAttributes(string json, IReadOnlyDictionary<string, AttributeDto> lookup)
    {
        var result = new List<AttributeLabelDto>();
        using var doc = JsonDocument.Parse(json);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var def = lookup.GetValueOrDefault(p.Name);
            var value = p.Value.ValueKind switch
            {
                JsonValueKind.Array => string.Join(", ", p.Value.EnumerateArray().Select(v => def?.LabelOf(v.ToString()) ?? v.ToString())),
                JsonValueKind.String => def?.LabelOf(p.Value.GetString()) ?? p.Value.GetString() ?? string.Empty,
                _ => p.Value.ToString() + (def?.Unit is { } unit ? $" {unit}" : string.Empty),
            };
            result.Add(new AttributeLabelDto(def?.Name ?? p.Name, value));
        }

        return result;
    }

    private async Task<Dictionary<Guid, AdminSellerDto>> SellersAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var briefs = await users.GetManyAsync(ids, ct);
        var listingCounts = await db.Set<Listing>()
            .Where(l => ids.Contains(l.SellerId) && l.Status != ListingStatus.Deleted)
            .GroupBy(l => l.SellerId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var reportCounts = await db.Set<ListingReport>()
            .Where(r => ids.Contains(r.SellerId) && r.Status == ReportStatus.Open)
            .GroupBy(r => r.SellerId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return ids.ToDictionary(id => id, id => briefs.GetValueOrDefault(id) is { } u
            ? new AdminSellerDto(u.Id, u.DisplayName, u.Username, u.Email, u.Status, u.CreatedAt, u.EmailVerified, u.PhoneVerified, u.IsFoundingSeller,
                listingCounts.GetValueOrDefault(id), reportCounts.GetValueOrDefault(id))
            : new AdminSellerDto(id, "(không còn tài khoản)", "?", null, "Deleted", DateTimeOffset.MinValue, false, false, false, 0, 0));
    }

    private async Task<List<ReportItemDto>> LoadReportsAsync(IQueryable<ListingReport> query, CancellationToken ct)
    {
        var rows = await query.AsNoTracking().OrderByDescending(r => r.CreatedAt).Take(200)
            .GroupJoin(db.Set<Listing>(), r => r.ListingId, l => l.Id, (r, ls) => new { r, ls })
            .SelectMany(x => x.ls.DefaultIfEmpty(), (x, l) => new { x.r, Seq = l == null ? (long?)null : l.Seq, Title = l == null ? null : l.Title })
            .ToListAsync(ct);
        var reporters = await users.GetManyAsync(rows.Select(x => x.r.ReporterId).Distinct().ToList(), ct);
        return rows.Select(x =>
        {
            var u = reporters.GetValueOrDefault(x.r.ReporterId);
            return new ReportItemDto(x.r.Id, x.r.Reason, ReportReasons.Labels.GetValueOrDefault(x.r.Reason, x.r.Reason), x.r.Note, x.r.Status.ToString(),
                x.r.CreatedAt, u?.DisplayName ?? "?", u?.Username ?? "?", x.r.ResolvedAt, x.r.Resolution, x.Seq, x.Title);
        }).ToList();
    }

    /// <summary>Đóng mọi báo cáo đang mở khớp điều kiện; trả danh sách người báo cáo (khác nhau) để gửi kết quả.</summary>
    private async Task<List<Guid>> ResolveOpenReportsAsync(System.Linq.Expressions.Expression<Func<ListingReport, bool>> filter,
        ReportStatus status, Guid actorId, string resolution, CancellationToken ct)
    {
        var open = await db.Set<ListingReport>().Where(r => r.Status == ReportStatus.Open).Where(filter).ToListAsync(ct);
        var now = clock.GetUtcNow();
        open.ForEach(r => r.Resolve(status, actorId, resolution.Length > 500 ? resolution[..500] : resolution, now));
        return open.Select(r => r.ReporterId).Distinct().ToList();
    }

    private async Task NotifyReportersAsync(IReadOnlyList<Guid> reporters, string what, bool upheld, CancellationToken ct, bool isSeller = false)
    {
        var target = isSeller ? what : $"tin “{what}”";
        var message = upheld
            ? $"Báo cáo của bạn về {target} đã được xử lý: chúng tôi xác nhận có vi phạm và đã xử lý theo quy chế. Cảm ơn bạn đã giúp Tủ Xinh an toàn hơn."
            : $"Báo cáo của bạn về {target} đã được kiểm tra: hiện chưa phát hiện vi phạm quy chế. Nếu bạn có thêm thông tin, hãy gửi báo cáo mới kèm mô tả chi tiết.";
        foreach (var reporter in reporters)
        {
            await notifier.NotifyAsync(reporter, NoticeCategories.ReportResult, "Kết quả xử lý báo cáo vi phạm", message, null, ct);
        }
    }

    private async Task<IReadOnlyList<ReasonTemplate>> RejectTemplatesAsync(CancellationToken ct) =>
        await settings.GetAsync<List<ReasonTemplate>>(SettingKeys.RejectReasons, [], ct);

    /// <summary>Lý do = câu mẫu (theo mã) + ghi chú thêm. Null nếu cả hai đều trống.</summary>
    private async Task<string?> BuildReasonAsync(string? code, string? note, CancellationToken ct)
    {
        var template = string.IsNullOrEmpty(code) ? null : (await RejectTemplatesAsync(ct)).FirstOrDefault(t => t.Code == code)?.Text;
        var extra = string.IsNullOrWhiteSpace(note) ? null : SellerListingsService.CleanText(note);
        var reason = (template, extra) switch
        {
            (null, null) => null,
            (not null, null) => template,
            (null, not null) => extra,
            _ => $"{template}. {extra}",
        };
        return reason is { Length: > 500 } ? reason[..500] : reason;
    }

    private static string? Trim(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim() is { } v && v.Length > max ? v[..max] : value.Trim();

    private static string Id(long seq) => seq.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static IResult Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult Problem(int status, string title, string code) =>
        TypedResults.Problem(title: title, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });
}

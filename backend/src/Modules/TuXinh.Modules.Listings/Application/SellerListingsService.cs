using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using Npgsql;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Listings.Infrastructure;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;
using TuXinh.SharedKernel.Storage;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Listings.Application;

/// <summary>
/// Người bán: tải ảnh, đăng tin, sửa, nháp, làm mới, ẩn/hiện, đã bán, gia hạn, xoá (mục 4.1–4.6).
/// Mọi kiểm tra (quyền sở hữu, giới hạn, trùng lặp, thuộc tính theo danh mục) nằm ở server — giao diện chỉ để tiện.
/// </summary>
internal sealed partial class SellerListingsService(
    AppDbContext db,
    ICatalogReader catalog,
    IPosterDirectory posters,
    IAppSettings settings,
    IFileStorage storage,
    IImageProcessor images,
    ICaptchaVerifier captcha,
    ContentScreening screening,
    ListingCardFactory cards,
    TimeProvider clock,
    ILogger<SellerListingsService> logger)
{
    private const int MaxUploadsPerDay = 200;
    private const int MaxDraftChars = 64 * 1024;
    private const int MaxMultiSelect = 5;
    private const int DuplicateImageDistance = 5; // số bit khác nhau tối đa giữa 2 dHash để coi là cùng ảnh
    private const double DuplicateTitleSimilarity = 0.6;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly GeometryFactory Geo = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(4326);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Trạng thái người bán còn thao tác được trên tin.
    private static readonly ListingStatus[] Editable =
        [ListingStatus.Active, ListingStatus.Pending, ListingStatus.Hidden, ListingStatus.Expired, ListingStatus.Rejected];

    // ---------------------------------------------------------------- Ảnh

    public async Task<IResult> UploadAsync(Guid userId, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return Invalid("file", "Chưa chọn ảnh.");
        }

        if (await CheckPostingOpenAsync(userId, ct) is { } closed)
        {
            return closed;
        }

        var maxMb = await settings.GetAsync(SettingKeys.MaxImageMb, 10, ct);
        if (file.Length > maxMb * 1024L * 1024)
        {
            return Invalid("file", $"Ảnh tối đa {maxMb} MB.");
        }

        var now = clock.GetUtcNow();
        var since = now.AddDays(-1);
        if (await db.Set<ListingUpload>().CountAsync(u => u.OwnerId == userId && u.CreatedAt > since, ct) >= MaxUploadsPerDay)
        {
            return Problem(StatusCodes.Status429TooManyRequests, "Bạn đã tải quá nhiều ảnh trong 24 giờ qua. Vui lòng thử lại sau.", "upload_quota");
        }

        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        ProcessedImage processed;
        try
        {
            processed = await images.ProcessListingImageAsync(bytes, await settings.GetAsync(SettingKeys.Watermark, false, ct), ct);
        }
        catch (InvalidImageException ex)
        {
            return Invalid("file", ex.Message);
        }

        var key = $"l/{now:yyyy}/{now:MM}/{Guid.CreateVersion7():N}";
        foreach (var (suffix, data) in processed.Variants)
        {
            await storage.PutAsync($"{key}_{suffix}.webp", data, "image/webp", ct);
        }

        var upload = new ListingUpload(userId, key, processed.Width, processed.Height, processed.PerceptualHash,
            processed.Variants.Values.Sum(v => (long)v.Length), now);
        db.Add(upload);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(ToDto(upload.Id, key, upload.Width, upload.Height));
    }

    // ---------------------------------------------------------------- Nháp

    public async Task<IResult> GetDraftAsync(Guid userId, long? seq, CancellationToken ct)
    {
        var listingId = seq is null ? null : await OwnedListingIdAsync(userId, seq.Value, ct);
        if (seq is not null && listingId is null)
        {
            return TypedResults.NotFound();
        }

        var draft = await db.Set<ListingDraft>().AsNoTracking().FirstOrDefaultAsync(d => d.OwnerId == userId && d.ListingId == listingId, ct);
        return draft is null ? TypedResults.NoContent() : TypedResults.Ok(ToDto(draft));
    }

    public async Task<IResult> SaveDraftAsync(Guid userId, long? seq, SaveDraftRequest body, CancellationToken ct)
    {
        string raw;
        try
        {
            raw = body.Data.GetRawText();
        }
        catch (InvalidOperationException)
        {
            return Invalid("data", "Nháp không hợp lệ."); // JSON chứa byte không phải UTF-8
        }

        if (body.Data.ValueKind != JsonValueKind.Object || raw.Length > MaxDraftChars)
        {
            return Invalid("data", "Nháp không hợp lệ.");
        }

        var listingId = seq is null ? null : await OwnedListingIdAsync(userId, seq.Value, ct);
        if (seq is not null && listingId is null)
        {
            return TypedResults.NotFound();
        }

        var now = clock.GetUtcNow();
        var draft = await db.Set<ListingDraft>().FirstOrDefaultAsync(d => d.OwnerId == userId && d.ListingId == listingId, ct);
        if (draft is null)
        {
            db.Add(new ListingDraft(userId, listingId, raw, now));
        }
        else
        {
            draft.Save(raw, now);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // 2 tab cùng lưu nháp lần đầu: bản kia đã tạo, lần lưu kế tiếp sẽ cập nhật.
        }

        return TypedResults.NoContent();
    }

    public async Task<IResult> DeleteDraftAsync(Guid userId, long? seq, CancellationToken ct)
    {
        var listingId = seq is null ? null : await OwnedListingIdAsync(userId, seq.Value, ct);
        await db.Set<ListingDraft>().Where(d => d.OwnerId == userId && d.ListingId == listingId).ExecuteDeleteAsync(ct);
        return TypedResults.NoContent();
    }

    // ---------------------------------------------------------------- Đăng tin

    public async Task<IResult> CreateAsync(Guid userId, SubmitListingRequest body, HttpContext http, CancellationToken ct)
    {
        if (await CheckPosterAsync(userId, ct) is { } denied)
        {
            return denied;
        }

        if (!await captcha.VerifyAsync(body.CaptchaToken, http.Connection.RemoteIpAddress?.ToString(), ct))
        {
            return Problem(StatusCodes.Status400BadRequest, "Xác minh chống spam không thành công. Vui lòng thử lại.", "captcha_failed");
        }

        var (resolved, errors) = await ValidateAsync(userId, body.Listing, null, ct);
        if (!body.AcceptCommitment)
        {
            errors["acceptCommitment"] = ["Bạn cần tích cam kết trước khi đăng tin."];
        }

        if (errors.Count > 0 || resolved is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var now = clock.GetUtcNow();
        var quota = await GetQuotaAsync(userId, now, ct);
        if (quota.PostedToday >= quota.DailyLimit)
        {
            return Problem(StatusCodes.Status429TooManyRequests,
                $"Bạn đã đăng {quota.DailyLimit} tin hôm nay — giới hạn của tài khoản. Xác thực số điện thoại để được đăng nhiều hơn.", "daily_limit");
        }

        if (await FindDuplicateAsync(userId, null, resolved, ct) is { } duplicate)
        {
            return Problem(StatusCodes.Status409Conflict,
                "Bạn đã có tin gần giống tin này. Hãy làm mới tin cũ thay vì đăng lại.", "duplicate",
                new() { ["duplicate"] = duplicate });
        }

        var screened = await screening.ScreenAsync(
            new ScreeningInput(userId, resolved.Category.Category.Id, resolved.Title, resolved.Description, resolved.Price, IsNewListing: true), ct);
        if (Blocked(screened) is { } blocked)
        {
            return blocked;
        }

        var listing = new Listing(userId, resolved.Category.Category.Id, resolved.Title, resolved.Description, resolved.Price,
            body.Listing.IsNegotiable, resolved.AttributesJson, resolved.Ward.ProvinceCode, resolved.Ward.Code, resolved.Location, now)
        {
            YoutubeId = resolved.YoutubeId,
        };
        listing.SetDelivery(resolved.Delivery, resolved.ShippingFee, now);
        listing.SyncImages(resolved.Images, now);
        listing.Submit(now, await settings.GetAsync(SettingKeys.ExpireDays, 30, ct), screened.ReviewFlags);
        db.Add(listing);
        resolved.Uploads.ForEach(u => u.AttachTo(listing.Id));

        db.Add(new ListingVersion(listing.Id, 1, "create", Snapshot(listing), userId, now));
        db.Add(new ListingCommitment(listing.Id, userId, await settings.GetAsync(SettingKeys.ListingCommitmentVersion, "1", ct), 1, now,
            http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString()));
        await db.Set<ListingDraft>().Where(d => d.OwnerId == userId && d.ListingId == null).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Listing {Seq} created by {UserId} with status {Status}", listing.Seq, userId, listing.Status);
        return TypedResults.Created($"/api/v1/listings/{listing.Seq}", new SubmitResult(listing.Seq, listing.Slug, listing.Status.ToString()));
    }

    public async Task<IResult> UpdateAsync(Guid userId, long seq, SubmitListingRequest body, HttpContext http, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().Include(l => l.Images).FirstOrDefaultAsync(l => l.Seq == seq && l.SellerId == userId, ct);
        if (listing is null || !Editable.Contains(listing.Status))
        {
            return TypedResults.NotFound();
        }

        if (await CheckPosterAsync(userId, ct) is { } denied)
        {
            return denied;
        }

        var (resolved, errors) = await ValidateAsync(userId, body.Listing, listing, ct);
        if (!body.AcceptCommitment)
        {
            errors["acceptCommitment"] = ["Bạn cần tích cam kết trước khi lưu tin."];
        }

        if (errors.Count > 0 || resolved is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var screened = await screening.ScreenAsync(
            new ScreeningInput(userId, resolved.Category.Category.Id, resolved.Title, resolved.Description, resolved.Price, IsNewListing: false), ct);
        if (Blocked(screened) is { } blocked)
        {
            return blocked;
        }

        var now = clock.GetUtcNow();
        listing.Update(resolved.Title, resolved.Description, resolved.Price, body.Listing.IsNegotiable, resolved.AttributesJson, now);
        listing.SetCategory(resolved.Category.Category.Id, now);
        listing.SetPlace(resolved.Ward.ProvinceCode, resolved.Ward.Code, resolved.Location, now);
        listing.YoutubeId = resolved.YoutubeId;
        listing.SetDelivery(resolved.Delivery, resolved.ShippingFee, now);
        listing.SyncImages(resolved.Images, now);
        resolved.Uploads.ForEach(u => u.AttachTo(listing.Id));

        // Tin bị từ chối / đang chờ duyệt: sửa xong thì gửi lại (hết dính quy tắc thì hiển thị luôn).
        // Tin đang hiển thị / ẩn / hết hạn mà nội dung mới dính quy tắc duyệt tay (mục 7.3) → quay về chờ duyệt.
        if (listing.Status is ListingStatus.Rejected or ListingStatus.Pending || screened.ReviewFlags.Count > 0)
        {
            listing.Submit(now, await settings.GetAsync(SettingKeys.ExpireDays, 30, ct), screened.ReviewFlags);
        }

        var version = await NextVersionAsync(listing.Id, ct);
        db.Add(new ListingVersion(listing.Id, version, "edit", Snapshot(listing), userId, now));
        db.Add(new ListingCommitment(listing.Id, userId, await settings.GetAsync(SettingKeys.ListingCommitmentVersion, "1", ct), version, now,
            http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString()));
        await db.Set<ListingDraft>().Where(d => d.OwnerId == userId && d.ListingId == listing.Id).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new SubmitResult(listing.Seq, listing.Slug, listing.Status.ToString()));
    }

    // ---------------------------------------------------------------- Quản lý tin

    public async Task<MyListingsPage> GetMineAsync(Guid userId, string? status, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var cooldown = await settings.GetAsync(SettingKeys.BumpCooldownHours, 24, ct);
        var counts = (await db.Set<Listing>().AsNoTracking()
                .Where(l => l.SellerId == userId && l.Status != ListingStatus.Deleted)
                .GroupBy(l => l.Status)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync(ct))
            .GroupBy(x => StatusGroup(x.Key))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Count));

        var query = db.Set<Listing>().AsNoTracking().Where(l => l.SellerId == userId && l.Status != ListingStatus.Deleted);
        query = status switch
        {
            "active" => query.Where(l => l.Status == ListingStatus.Active),
            "pending" => query.Where(l => l.Status == ListingStatus.Pending),
            "hidden" => query.Where(l => l.Status == ListingStatus.Hidden || l.Status == ListingStatus.Suspended),
            "sold" => query.Where(l => l.Status == ListingStatus.Sold),
            "expired" => query.Where(l => l.Status == ListingStatus.Expired),
            "rejected" => query.Where(l => l.Status == ListingStatus.Rejected || l.Status == ListingStatus.Removed),
            _ => query,
        };

        var rows = await query
            .OrderByDescending(l => l.UpdatedAt)
            .Take(200)
            .Select(l => new
            {
                l.Seq, l.Slug, l.Title, l.Price, l.IsNegotiable, l.Status, l.StatusReason, l.ViewCount, l.FavoriteCount, l.ContactCount,
                l.BumpedAt, l.ExpiresAt, l.UpdatedAt,
                Cover = l.Images.OrderBy(i => i.SortOrder).Select(i => i.StorageKey).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var items = rows.Select(r => new MyListingItem(
            r.Seq, r.Slug, r.Title, r.Price, r.IsNegotiable, r.Status.ToString(), r.StatusReason,
            r.Cover is null ? null : cards.ImageUrl(r.Cover, "sm"),
            r.ViewCount, r.FavoriteCount, r.ContactCount, r.BumpedAt, r.ExpiresAt,
            r.Status == ListingStatus.Active ? r.BumpedAt.AddHours(cooldown) : null,
            r.UpdatedAt)).ToList();

        return new MyListingsPage(items, counts, await GetQuotaAsync(userId, now, ct));
    }

    public async Task<IResult> GetEditableAsync(Guid userId, long seq, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().AsNoTracking().Include(l => l.Images)
            .FirstOrDefaultAsync(l => l.Seq == seq && l.SellerId == userId, ct);
        if (listing is null || !Editable.Contains(listing.Status))
        {
            return TypedResults.NotFound();
        }

        var category = await catalog.GetCategoryAsync(listing.CategoryId, ct);
        var attributes = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(listing.Attributes, Json) ?? [];
        var imageList = listing.Images.OrderBy(i => i.SortOrder).ToList();
        var draft = await db.Set<ListingDraft>().AsNoTracking().FirstOrDefaultAsync(d => d.OwnerId == userId && d.ListingId == listing.Id, ct);

        return TypedResults.Ok(new EditableListing(
            listing.Seq, listing.Slug, listing.Status.ToString(), listing.StatusReason,
            new ListingInput(category?.Category.Slug, listing.Title, listing.Description, listing.Price, listing.IsNegotiable, attributes,
                listing.WardCode, listing.YoutubeId is null ? null : $"https://youtu.be/{listing.YoutubeId}", imageList.Select(i => i.Id).ToList(),
                DeliveryCodes.ToCodes(listing.Delivery), DeliveryCodes.ToCode(listing.ShippingFee)),
            listing.ProvinceCode,
            imageList.Select(i => ToDto(i.Id, i.StorageKey, i.Width, i.Height)).ToList(),
            draft is null ? null : ToDto(draft)));
    }

    /// <summary>"Làm mới" (mục 4.3): mỗi tin 1 lần / 24 giờ, mỗi tài khoản 5 lượt / ngày (admin chỉnh), có ghi log.</summary>
    public async Task<IResult> BumpAsync(Guid userId, long seq, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().FirstOrDefaultAsync(l => l.Seq == seq && l.SellerId == userId, ct);
        if (listing is null)
        {
            return TypedResults.NotFound();
        }

        if (await CheckPostingOpenAsync(userId, ct) is { } closed)
        {
            return closed;
        }

        if (listing.Status != ListingStatus.Active)
        {
            return Problem(StatusCodes.Status409Conflict, "Chỉ làm mới được tin đang hiển thị.", "invalid_status");
        }

        var now = clock.GetUtcNow();
        var cooldown = await settings.GetAsync(SettingKeys.BumpCooldownHours, 24, ct);
        var next = listing.BumpedAt.AddHours(cooldown);
        if (next > now)
        {
            return Problem(StatusCodes.Status429TooManyRequests, $"Tin này được làm mới lại lúc {next.ToOffset(VietnamOffset):HH:mm dd/MM}.",
                "bump_cooldown", new() { ["nextBumpAt"] = next });
        }

        var quota = await GetQuotaAsync(userId, now, ct);
        if (quota.BumpsToday >= quota.BumpDailyLimit)
        {
            return Problem(StatusCodes.Status429TooManyRequests, $"Bạn đã dùng hết {quota.BumpDailyLimit} lượt làm mới hôm nay.", "bump_daily_limit");
        }

        listing.Bump(now);
        db.Add(new ListingBump(listing.Id, userId, now));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new { bumpedAt = now, nextBumpAt = now.AddHours(cooldown) });
    }

    public Task<IResult> MarkSoldAsync(Guid userId, long seq, CancellationToken ct) =>
        ChangeAsync(userId, seq, "sold", (l, now) => l.MarkSold(now), ct);

    public Task<IResult> HideAsync(Guid userId, long seq, CancellationToken ct) =>
        ChangeAsync(userId, seq, null, (l, now) => l.Hide(now), ct);

    public Task<IResult> ShowAsync(Guid userId, long seq, CancellationToken ct) =>
        ChangeAsync(userId, seq, null, (l, now) => l.Unhide(now), ct);

    public async Task<IResult> RenewAsync(Guid userId, long seq, CancellationToken ct)
    {
        if (await CheckPostingOpenAsync(userId, ct) is { } closed)
        {
            return closed;
        }

        var days = await settings.GetAsync(SettingKeys.ExpireDays, 30, ct);
        return await ChangeAsync(userId, seq, null, (l, now) => l.Renew(now, days), ct);
    }

    public Task<IResult> DeleteAsync(Guid userId, long seq, CancellationToken ct) =>
        ChangeAsync(userId, seq, "delete", (l, now) => l.SoftDelete(now), ct);

    private async Task<IResult> ChangeAsync(Guid userId, long seq, string? versionAction, Action<Listing, DateTimeOffset> change, CancellationToken ct)
    {
        var listing = await db.Set<Listing>().Include(l => l.Images).FirstOrDefaultAsync(l => l.Seq == seq && l.SellerId == userId, ct);
        if (listing is null || listing.Status is ListingStatus.Deleted)
        {
            return TypedResults.NotFound();
        }

        var now = clock.GetUtcNow();
        try
        {
            change(listing, now);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(StatusCodes.Status409Conflict, ex.Message, "invalid_status");
        }

        if (versionAction is not null)
        {
            db.Add(new ListingVersion(listing.Id, await NextVersionAsync(listing.Id, ct), versionAction, Snapshot(listing), userId, now));
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new { status = listing.Status.ToString() });
    }

    // ---------------------------------------------------------------- Kiểm tra

    private sealed record Resolved(
        CategoryDetail Category,
        WardDto Ward,
        Point Location,
        string Title,
        string Description,
        decimal Price,
        string AttributesJson,
        string? YoutubeId,
        DeliveryMethods Delivery,
        ShippingFeePayer? ShippingFee,
        List<ListingImageInput> Images,
        List<ListingUpload> Uploads);

    /// <summary>Mức xác thực tối thiểu (mục 6.4), tài khoản còn hoạt động, đã đồng ý điều khoản phiên bản mới (mục 6.7).</summary>
    private async Task<IResult?> CheckPosterAsync(Guid userId, CancellationToken ct)
    {
        var poster = await posters.GetAsync(userId, ct);
        if (poster is null || !poster.Active)
        {
            return Problem(StatusCodes.Status403Forbidden, "Tài khoản không được phép đăng tin.", "account_locked");
        }

        if (!poster.IsStaff && await PostingStaffOnlyAsync(ct))
        {
            return PostingClosed();
        }

        var level = await settings.GetAsync(SettingKeys.MinVerificationToPost, "email", ct);
        if (level == "phone" && !poster.PhoneVerified)
        {
            return Problem(StatusCodes.Status403Forbidden, "Bạn cần xác thực số điện thoại trước khi đăng tin.", "phone_not_verified");
        }

        if (level == "email" && !poster.EmailVerified && !poster.PhoneVerified)
        {
            return Problem(StatusCodes.Status403Forbidden,
                "Bạn cần xác thực email trước khi đăng tin. Mở link trong email chúng tôi đã gửi, hoặc gửi lại trong trang Tài khoản.", "email_not_verified");
        }

        if (poster.HasPendingConsents)
        {
            return Problem(StatusCodes.Status403Forbidden,
                "Điều khoản đã được cập nhật. Vui lòng đồng ý trong trang Tài khoản trước khi đăng tin.", "consent_required");
        }

        return null;
    }

    private async Task<bool> PostingStaffOnlyAsync(CancellationToken ct) =>
        await settings.GetAsync(SettingKeys.PostingMode, PostingModes.Staff, ct) == PostingModes.Staff;

    private static IResult PostingClosed() => Problem(StatusCodes.Status403Forbidden,
        "Tủ Xinh hiện chỉ đăng bán đồ của shop. Bạn muốn ký gửi đồ thì liên hệ shop nhé.", "posting_closed");

    /// <summary>Chỉ shop đăng tin (listing.posting_mode = "staff"): chặn tải ảnh, làm mới, gia hạn của người dùng thường.</summary>
    private async Task<IResult?> CheckPostingOpenAsync(Guid userId, CancellationToken ct)
    {
        if (!await PostingStaffOnlyAsync(ct))
        {
            return null;
        }

        return (await posters.GetAsync(userId, ct))?.IsStaff == true ? null : PostingClosed();
    }

    private async Task<(Resolved? Value, Dictionary<string, string[]> Errors)> ValidateAsync(
        Guid userId, ListingInput input, Listing? existing, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();

        var title = Spaces().Replace(input.Title?.Trim() ?? string.Empty, " ");
        if (title.Length is < 5 or > 120)
        {
            errors["title"] = ["Tiêu đề từ 5 đến 120 ký tự."];
        }

        var description = CleanText(input.Description);
        if (description.Length < 10)
        {
            errors["description"] = ["Mô tả tối thiểu 10 ký tự: tình trạng, số lần mặc, lỗi (nếu có)…"];
        }
        else if (description.Length > 5000)
        {
            errors["description"] = ["Mô tả tối đa 5.000 ký tự."];
        }

        var price = input.Price ?? -1;
        if (price < 1000 || price > 1_000_000_000 || price != decimal.Truncate(price))
        {
            errors["price"] = ["Giá từ 1.000 đ đến 1 tỷ đ."];
        }

        CategoryDetail? category = null;
        if (string.IsNullOrWhiteSpace(input.CategorySlug) || (category = await catalog.GetCategoryAsync(input.CategorySlug, ct)) is null)
        {
            errors["categorySlug"] = ["Chọn danh mục."];
        }
        else if (category.Children.Count > 0)
        {
            errors["categorySlug"] = ["Chọn danh mục chi tiết hơn (vd: Đầm → Đầm dự tiệc)."];
        }

        var attributesJson = category is null ? "{}" : NormalizeAttributes(category, input.Attributes, errors);

        WardDto? ward = null;
        if (string.IsNullOrWhiteSpace(input.WardCode) || (ward = await catalog.GetWardAsync(input.WardCode, ct)) is null)
        {
            errors["wardCode"] = ["Chọn phường/xã."];
        }

        string? youtubeId = null;
        if (!string.IsNullOrWhiteSpace(input.YoutubeUrl))
        {
            youtubeId = ParseYoutubeId(input.YoutubeUrl.Trim());
            if (youtubeId is null)
            {
                errors["youtubeUrl"] = ["Link YouTube không hợp lệ."];
            }
        }

        var (delivery, shippingFee) = ParseDelivery(input, errors);

        var (imageInputs, uploads) = await ResolveImagesAsync(userId, input.ImageIds ?? [], existing, errors, ct);

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new Resolved(category!, ward!, Geo.CreatePoint(new Coordinate(ward!.Longitude, ward.Latitude)), title, description, price,
            attributesJson, youtubeId, delivery, shippingFee, imageInputs, uploads), errors);
    }

    private static (DeliveryMethods, ShippingFeePayer?) ParseDelivery(ListingInput input, Dictionary<string, string[]> errors)
    {
        var delivery = DeliveryMethods.None;
        foreach (var code in input.Delivery ?? [])
        {
            if (!DeliveryCodes.Methods.TryGetValue(code, out var method))
            {
                errors["delivery"] = ["Hình thức giao hàng không hợp lệ."];
                return (DeliveryMethods.None, null);
            }

            delivery |= method;
        }

        if (delivery == DeliveryMethods.None)
        {
            errors["delivery"] = ["Chọn ít nhất 1 hình thức giao hàng."];
            return (delivery, null);
        }

        if (!DeliveryCodes.Ships(delivery))
        {
            return (delivery, null);
        }

        if (input.ShippingFee is null || !DeliveryCodes.FeePayers.TryGetValue(input.ShippingFee, out var payer))
        {
            errors["shippingFee"] = ["Chọn ai trả phí ship."];
            return (delivery, null);
        }

        return (delivery, payer);
    }

    private async Task<(List<ListingImageInput>, List<ListingUpload>)> ResolveImagesAsync(
        Guid userId, IReadOnlyList<Guid> ids, Listing? existing, Dictionary<string, string[]> errors, CancellationToken ct)
    {
        var max = await settings.GetAsync(SettingKeys.MaxImages, 10, ct);
        var distinct = ids.Distinct().ToList();
        if (distinct.Count == 0)
        {
            errors["imageIds"] = ["Thêm ít nhất 1 ảnh."];
            return ([], []);
        }

        if (distinct.Count > max)
        {
            errors["imageIds"] = [$"Tối đa {max} ảnh mỗi tin."];
            return ([], []);
        }

        var existingId = existing?.Id;
        var uploads = await db.Set<ListingUpload>()
            .Where(u => distinct.Contains(u.Id) && u.OwnerId == userId && (u.ListingId == null || u.ListingId == existingId))
            .ToListAsync(ct);
        var result = new List<ListingImageInput>();
        foreach (var id in distinct)
        {
            if (existing?.Images.FirstOrDefault(i => i.Id == id) is { } kept)
            {
                result.Add(new ListingImageInput(kept.Id, kept.StorageKey, kept.Width, kept.Height, kept.ImageHash));
            }
            else if (uploads.FirstOrDefault(u => u.Id == id) is { } upload)
            {
                result.Add(new ListingImageInput(upload.Id, upload.StorageKey, upload.Width, upload.Height, upload.Hash));
            }
            else
            {
                errors["imageIds"] = ["Có ảnh không còn tồn tại, vui lòng tải lại ảnh."];
                return ([], []);
            }
        }

        return (result, uploads);
    }

    /// <summary>Chỉ giữ thuộc tính của danh mục, đúng kiểu, đúng giá trị cho phép; báo lỗi thuộc tính bắt buộc còn thiếu.</summary>
    private static string NormalizeAttributes(CategoryDetail category, Dictionary<string, JsonElement>? given, Dictionary<string, string[]> errors)
    {
        given ??= [];
        var result = new Dictionary<string, object>();
        foreach (var def in category.Attributes)
        {
            var key = $"attributes.{def.Code}";
            if (!given.TryGetValue(def.Code, out var value) || IsEmpty(value))
            {
                if (def.IsRequired)
                {
                    errors[key] = [$"Chọn {def.Name.ToLowerInvariant()}."];
                }

                continue;
            }

            var options = def.Options.Select(o => o.Value).ToHashSet();
            switch (def.DataType)
            {
                case "SingleSelect" when value.ValueKind == JsonValueKind.String:
                    var single = value.GetString()!.Trim();
                    if (options.Contains(single) || (def.AllowCustomValue && single.Length <= 60 && !single.Any(char.IsControl)))
                    {
                        result[def.Code] = single;
                    }
                    else
                    {
                        errors[key] = [$"{def.Name} không hợp lệ."];
                    }

                    break;
                case "MultiSelect" when value.ValueKind == JsonValueKind.Array:
                    var values = value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).Distinct().ToList();
                    if (values.Count is > 0 and <= MaxMultiSelect && values.All(options.Contains))
                    {
                        result[def.Code] = values;
                    }
                    else
                    {
                        errors[key] = [$"{def.Name}: chọn 1–{MaxMultiSelect} giá trị trong danh sách."];
                    }

                    break;
                case "Number":
                    decimal? number = value.ValueKind switch
                    {
                        JsonValueKind.Number when value.TryGetDecimal(out var d) => d,
                        JsonValueKind.String when decimal.TryParse(value.GetString(), System.Globalization.NumberStyles.Number,
                            System.Globalization.CultureInfo.InvariantCulture, out var d) => d,
                        _ => null,
                    };
                    if (number is > 0 and <= 1000)
                    {
                        result[def.Code] = Math.Round(number.Value, 1);
                    }
                    else
                    {
                        errors[key] = [$"{def.Name} từ 1 đến 1000{(def.Unit is null ? string.Empty : " " + def.Unit)}."];
                    }

                    break;
                case "Text" when value.ValueKind == JsonValueKind.String:
                    var text = value.GetString()!.Trim();
                    if (text.Length <= 100 && !text.Any(char.IsControl))
                    {
                        result[def.Code] = text;
                    }
                    else
                    {
                        errors[key] = [$"{def.Name} tối đa 100 ký tự."];
                    }

                    break;
                default:
                    errors[key] = [$"{def.Name} không hợp lệ."];
                    break;
            }
        }

        return JsonSerializer.Serialize(result, Json);

        static bool IsEmpty(JsonElement v) =>
            v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || (v.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(v.GetString()))
            || (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 0);
    }

    /// <summary>
    /// Tin trùng (mục 4.1): cùng người đăng, còn hiển thị/chờ duyệt/ẩn/hết hạn, và tiêu đề gần giống (trigram)
    /// hoặc có ảnh gần trùng (dHash lệch ≤ 5 bit).
    /// </summary>
    private async Task<DuplicateInfo?> FindDuplicateAsync(Guid userId, Guid? excludeId, Resolved resolved, CancellationToken ct)
    {
        var hashes = resolved.Images.Select(i => i.Hash).Where(h => h != 0).Distinct().ToArray();
        var cooldown = await settings.GetAsync(SettingKeys.BumpCooldownHours, 24, ct);
        var row = await db.Database.SqlQueryRaw<DuplicateRow>(
            """
            SELECT l.seq, l.slug, l.title, l.status, l.bumped_at
            FROM listings.listings l
            WHERE l.seller_id = @seller
              AND l.status IN ('Active', 'Pending', 'Hidden', 'Expired', 'Suspended')
              AND (@exclude::uuid IS NULL OR l.id <> @exclude::uuid)
              AND (
                    similarity(l.search_text, @text) >= @threshold
                 OR EXISTS (
                        SELECT 1 FROM listings.listing_images i, unnest(@hashes::bigint[]) AS h(v)
                        WHERE i.listing_id = l.id AND i.image_hash <> 0
                          AND bit_count((i.image_hash # h.v)::bit(64)) <= @distance)
              )
            ORDER BY l.bumped_at DESC
            LIMIT 1
            """,
            new NpgsqlParameter("seller", userId),
            new NpgsqlParameter("exclude", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)excludeId ?? DBNull.Value },
            new NpgsqlParameter("text", VietnameseText.Normalize(resolved.Title)),
            new NpgsqlParameter("threshold", DuplicateTitleSimilarity),
            new NpgsqlParameter("hashes", hashes),
            new NpgsqlParameter("distance", DuplicateImageDistance))
            .FirstOrDefaultAsync(ct);

        return row is null ? null
            : new DuplicateInfo(row.Seq, row.Slug, row.Title, row.Status, row.Status == "Active" ? row.BumpedAt.AddHours(cooldown) : null);
    }

    private sealed record DuplicateRow(long Seq, string Slug, string Title, string Status, DateTimeOffset BumpedAt);

    private async Task<SellerQuota> GetQuotaAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var dayStart = VietnamDayStart(now);
        var limits = await settings.GetAsync(SettingKeys.DailyLimit, new DailyLimitSetting(5, 20), ct);
        var phoneVerified = (await posters.GetAsync(userId, ct))?.PhoneVerified == true;
        // Đếm cả tin đã xoá: xoá rồi đăng lại không lách được giới hạn.
        var posted = await db.Set<Listing>().CountAsync(l => l.SellerId == userId && l.CreatedAt >= dayStart, ct);
        var bumps = await db.Set<ListingBump>().CountAsync(b => b.UserId == userId && b.At >= dayStart, ct);
        return new SellerQuota(
            posted,
            phoneVerified ? limits.PhoneVerified : limits.Basic,
            bumps,
            await settings.GetAsync(SettingKeys.BumpDailyPerUser, 5, ct),
            await settings.GetAsync(SettingKeys.BumpCooldownHours, 24, ct));
    }

    /// <summary>Tin có từ khoá "chặn hẳn" (mục 7.3): không cho gửi, nói rõ từ nào để người bán sửa.</summary>
    private static IResult? Blocked(ScreeningResult screened) =>
        screened.BlockedTerms.Count == 0
            ? null
            : TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["description"] =
                    [
                        $"Tin có từ không được phép đăng: {string.Join(", ", screened.BlockedTerms.Select(t => $"“{t}”"))}. " +
                        "Xem danh sách hàng cấm đăng ở đầu trang, sửa lại tiêu đề / mô tả rồi gửi lại.",
                    ],
                },
                title: "Tin có nội dung không được phép đăng.",
                extensions: new Dictionary<string, object?> { ["code"] = "banned_keyword" });

    private async Task<Guid?> OwnedListingIdAsync(Guid userId, long seq, CancellationToken ct) =>
        await db.Set<Listing>().Where(l => l.Seq == seq && l.SellerId == userId && Editable.Contains(l.Status))
            .Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);

    private async Task<int> NextVersionAsync(Guid listingId, CancellationToken ct) =>
        (await db.Set<ListingVersion>().Where(v => v.ListingId == listingId).MaxAsync(v => (int?)v.Version, ct) ?? 0) + 1;

    private static string Snapshot(Listing l) => JsonSerializer.Serialize(new
    {
        l.Title,
        l.Description,
        l.Price,
        l.IsNegotiable,
        l.CategoryId,
        Attributes = JsonDocument.Parse(l.Attributes).RootElement,
        l.ProvinceCode,
        l.WardCode,
        l.YoutubeId,
        Delivery = DeliveryCodes.ToCodes(l.Delivery),
        ShippingFee = DeliveryCodes.ToCode(l.ShippingFee),
        Status = l.Status.ToString(),
        Images = l.Images.OrderBy(i => i.SortOrder).Select(i => i.StorageKey).ToList(),
    }, Json);

    private UploadedImageDto ToDto(Guid id, string key, int width, int height) =>
        new(id, cards.ImageUrl(key, "md"), cards.ImageUrl(key, "sm"), width, height);

    private static DraftDto ToDto(ListingDraft d) => new(JsonDocument.Parse(d.Data).RootElement.Clone(), d.UpdatedAt);

    private static string StatusGroup(ListingStatus s) => s switch
    {
        ListingStatus.Removed => "rejected",
        ListingStatus.Suspended => "hidden",

        _ => s.ToString().ToLowerInvariant(),
    };

    internal static DateTimeOffset VietnamDayStart(DateTimeOffset now)
    {
        var local = now.ToOffset(VietnamOffset);
        // Npgsql chỉ nhận DateTimeOffset UTC cho cột timestamptz.
        return new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, VietnamOffset).ToUniversalTime();
    }

    /// <summary>Chữ thuần (mục 4.1): bỏ ký tự điều khiển, giữ xuống dòng, gộp quá 2 dòng trống.</summary>
    internal static string CleanText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = new string(text.Replace("\r\n", "\n").Replace('\r', '\n').Where(c => c == '\n' || !char.IsControl(c)).ToArray());
        return BlankLines().Replace(cleaned, "\n\n").Trim();
    }

    /// <summary>youtu.be/ID, youtube.com/watch?v=ID, /shorts/ID, /embed/ID → ID 11 ký tự.</summary>
    internal static string? ParseYoutubeId(string url)
    {
        var match = YoutubeRegex().Match(url);
        return match.Success ? match.Groups["id"].Value : null;
    }

    private static IResult Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult Problem(int status, string title, string code, Dictionary<string, object?>? extra = null)
    {
        var extensions = extra ?? [];
        extensions["code"] = code;
        return TypedResults.Problem(title: title, statusCode: status, extensions: extensions);
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"^(?:https?://)?(?:www\.|m\.)?(?:youtube\.com/(?:watch\?(?:.*&)?v=|shorts/|embed/)|youtu\.be/)(?<id>[A-Za-z0-9_-]{11})(?:[?&#/].*)?$")]
    private static partial Regex YoutubeRegex();
}

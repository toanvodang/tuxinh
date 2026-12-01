using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Storage;

namespace TuXinh.Modules.Users.Application;

/// <summary>Đọc thông tin tài khoản của chính người đang đăng nhập.</summary>
internal sealed class MeQueries(AppDbContext db, ConsentService consents)
{
    public async Task<MeDto> GetAsync(Guid userId, CancellationToken ct)
    {
        var u = await db.Set<User>().AsNoTracking().FirstAsync(x => x.Id == userId, ct);
        var logins = await db.Set<UserLogin>().AsNoTracking()
            .Where(l => l.UserId == userId)
            .OrderBy(l => l.CreatedAt)
            .Select(l => new LinkedLoginDto(l.Provider, l.ProviderName, l.CreatedAt))
            .ToListAsync(ct);

        return new MeDto(
            u.Id, u.Email, u.EmailVerifiedAt is not null, u.DisplayName, u.Username, u.AvatarUrl, u.Bio,
            u.Phone, u.PhoneVerifiedAt is not null, u.ShowPhone, u.ZaloUrl, u.ProvinceCode,
            u.PasswordHash is not null, logins,
            new EmailPrefsDto(u.EmailOnFollowedSeller, u.EmailOnFavoriteChange, u.EmailOnSavedSearch, u.EmailOnListingStatus),
            await consents.PendingAsync(userId, ct),
            u.CreatedAt,
            u.AdminRole,
            u.TwoFactorEnabled);
    }
}

/// <summary>Trang Tài khoản (mục 6.2, 6.8): hồ sơ, cài đặt, mật khẩu, email, phiên đăng nhập, nhật ký, liên kết MXH, đồng ý.</summary>
internal sealed class MeService(
    AppDbContext db,
    MeQueries me,
    AuthService auth,
    AuditLog audit,
    ConsentService consents,
    ICatalogReader catalog,
    IPasswordHasher<User> hasher,
    Infrastructure.SessionValidator sessions,
    IFileStorage storage,
    IImageProcessor images,
    TimeProvider clock)
{
    private const long MaxAvatarBytes = 10 * 1024 * 1024;

    private const int AuditPageSize = 30;

    public async Task<IResult> UpdateProfileAsync(Guid userId, UpdateProfileRequest body, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (Validation.CheckDisplayName(body.DisplayName) is { } nameError)
        {
            errors["displayName"] = [nameError];
        }

        var username = body.Username?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!Validation.IsUsername(username))
        {
            errors["username"] = ["Tên đường dẫn 3–30 ký tự, chỉ gồm chữ thường không dấu, số và dấu gạch ngang (vd: shop-thao-vy)."];
        }

        var bio = string.IsNullOrWhiteSpace(body.Bio) ? null : body.Bio.Trim();
        if (bio is { Length: > 500 })
        {
            errors["bio"] = ["Giới thiệu tối đa 500 ký tự."];
        }

        string? phone = null;
        if (!string.IsNullOrWhiteSpace(body.Phone))
        {
            phone = Validation.NormalizePhone(body.Phone);
            if (phone is null)
            {
                errors["phone"] = ["Số điện thoại di động không hợp lệ (vd: 0901 234 567)."];
            }
        }

        var zalo = string.IsNullOrWhiteSpace(body.ZaloUrl) ? null : body.ZaloUrl.Trim();
        if (zalo is not null && !Validation.IsZaloUrl(zalo))
        {
            errors["zaloUrl"] = ["Link Zalo dạng https://zalo.me/tên-hoặc-số."];
        }

        var province = string.IsNullOrWhiteSpace(body.ProvinceCode) ? null : body.ProvinceCode.Trim();
        if (province is not null && (await catalog.GetProvincesAsync(ct)).All(p => p.Code != province))
        {
            errors["provinceCode"] = ["Tỉnh/thành không hợp lệ."];
        }

        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (!errors.ContainsKey("username") && username != user.Username
            && await db.Set<User>().AnyAsync(u => u.Username == username, ct))
        {
            errors["username"] = ["Tên đường dẫn này đã có người dùng."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var displayName = body.DisplayName.Trim();
        audit.Changes(userId, AuditActions.ProfileChanged,
            ("displayName", user.DisplayName, displayName),
            ("username", user.Username, username),
            ("bio", user.Bio, bio),
            ("phone", user.Phone, phone),
            ("zaloUrl", user.ZaloUrl, zalo),
            ("provinceCode", user.ProvinceCode, province));

        if (phone != user.Phone)
        {
            // Số mới chưa được xác thực OTP (OTP SĐT: giai đoạn sau).
            user.PhoneVerifiedAt = null;
        }

        user.DisplayName = displayName;
        user.Username = username;
        user.Bio = bio;
        user.Phone = phone;
        user.ZaloUrl = zalo;
        user.ProvinceCode = province;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["username"] = ["Tên đường dẫn này đã có người dùng."] });
        }

        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    public async Task<IResult> UpdateSettingsAsync(Guid userId, UpdateSettingsRequest body, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        audit.Changes(userId, AuditActions.SettingsChanged,
            ("showPhone", Bool(user.ShowPhone), Bool(body.ShowPhone)),
            ("emailOnFollowedSeller", Bool(user.EmailOnFollowedSeller), Bool(body.EmailOnFollowedSeller)),
            ("emailOnFavoriteChange", Bool(user.EmailOnFavoriteChange), Bool(body.EmailOnFavoriteChange)),
            ("emailOnSavedSearch", Bool(user.EmailOnSavedSearch), Bool(body.EmailOnSavedSearch)),
            ("emailOnListingStatus", Bool(user.EmailOnListingStatus), Bool(body.EmailOnListingStatus)));

        user.ShowPhone = body.ShowPhone;
        user.EmailOnFollowedSeller = body.EmailOnFollowedSeller;
        user.EmailOnFavoriteChange = body.EmailOnFavoriteChange;
        user.EmailOnSavedSearch = body.EmailOnSavedSearch;
        user.EmailOnListingStatus = body.EmailOnListingStatus;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    /// <summary>Đổi (hoặc đặt lần đầu) mật khẩu. Đăng xuất mọi thiết bị khác, giữ phiên hiện tại.</summary>
    public async Task<IResult> ChangePasswordAsync(Guid userId, Guid? currentSessionId, ChangePasswordRequest body, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (user.PasswordHash is not null
            && hasher.VerifyHashedPassword(user, user.PasswordHash, body.CurrentPassword ?? string.Empty) == PasswordVerificationResult.Failed)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["currentPassword"] = ["Mật khẩu hiện tại không đúng."] });
        }

        if (Validation.CheckPassword(body.NewPassword) is { } passwordError)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = [passwordError] });
        }

        user.PasswordHash = hasher.HashPassword(user, body.NewPassword);
        audit.Add(userId, AuditActions.PasswordChanged);
        await auth.RevokeAllSessionsAsync(userId, currentSessionId, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    /// <summary>Đổi/thêm email: email mới chưa xác thực cho tới khi bấm link gửi tới nó.</summary>
    public async Task<IResult> ChangeEmailAsync(Guid userId, ChangeEmailRequest body, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (user.PasswordHash is not null
            && hasher.VerifyHashedPassword(user, user.PasswordHash, body.CurrentPassword ?? string.Empty) == PasswordVerificationResult.Failed)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["currentPassword"] = ["Mật khẩu hiện tại không đúng."] });
        }

        if (!Validation.IsEmail(body.Email))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Email không hợp lệ."] });
        }

        var normalized = User.NormalizeEmail(body.Email);
        if (normalized == user.EmailNormalized)
        {
            return TypedResults.Ok(await me.GetAsync(userId, ct));
        }

        if (await db.Set<User>().AnyAsync(u => u.EmailNormalized == normalized, ct))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Email này đã thuộc tài khoản khác."] });
        }

        var now = clock.GetUtcNow();
        var old = user.Email;
        user.SetEmail(body.Email);
        audit.Add(userId, AuditActions.EmailChanged, "email", old, user.Email);
        await auth.InvalidateTokensAsync(userId, UserTokenPurpose.VerifyEmail, now, ct);
        auth.QueueVerificationEmail(user, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Email này đã thuộc tài khoản khác."] });
        }

        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    public async Task<IReadOnlyList<SessionDto>> GetSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rows = await db.Set<UserSession>().AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .ToListAsync(ct);
        return rows
            .Select(s => new SessionDto(s.Id, s.Method, DeviceDescriber.Describe(s.UserAgent), s.Ip, s.CreatedAt, s.LastSeenAt, s.Id == currentSessionId))
            .ToList();
    }

    /// <summary>Đăng xuất một thiết bị từ xa (mục 6.8). Có hiệu lực ngay trên server này, tối đa 30 giây nếu chạy nhiều server.</summary>
    public async Task<IResult> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var session = await db.Set<UserSession>().FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
        if (session is null)
        {
            return TypedResults.NotFound();
        }

        if (session.RevokedAt is null)
        {
            session.Revoke(clock.GetUtcNow());
            sessions.Forget(session.Id);
            audit.Add(userId, AuditActions.SessionRevoked, "device", null, DeviceDescriber.Describe(session.UserAgent));
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.NoContent();
    }

    public async Task<IResult> RevokeOtherSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken ct)
    {
        await auth.RevokeAllSessionsAsync(userId, currentSessionId, clock.GetUtcNow(), ct);
        audit.Add(userId, AuditActions.SessionRevoked, "device", null, "all_others");
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Nhật ký tài khoản, mới nhất trước. <paramref name="before"/>: id dòng cuối của trang trước.</summary>
    public async Task<AuditPage> GetAuditAsync(Guid userId, long? before, CancellationToken ct)
    {
        var query = db.Set<UserAuditEntry>().AsNoTracking().Where(a => a.UserId == userId);
        if (before is { } b)
        {
            query = query.Where(a => a.Id < b);
        }

        var rows = await query.OrderByDescending(a => a.Id).Take(AuditPageSize + 1).ToListAsync(ct);
        var next = rows.Count > AuditPageSize ? rows[AuditPageSize - 1].Id : (long?)null;
        return new AuditPage(
            rows.Take(AuditPageSize)
                .Select(a => new AuditEntryDto(a.Action, a.Field, a.OldValue, a.NewValue, a.At, a.Ip, DeviceDescriber.Describe(a.UserAgent)))
                .ToList(),
            next);
    }

    /// <summary>Gỡ Facebook/Zalo. Không cho gỡ cách đăng nhập cuối cùng (sẽ mất tài khoản).</summary>
    public async Task<IResult> UnlinkAsync(Guid userId, string provider, CancellationToken ct)
    {
        var login = await db.Set<UserLogin>().FirstOrDefaultAsync(l => l.UserId == userId && l.Provider == provider, ct);
        if (login is null)
        {
            return TypedResults.NotFound();
        }

        var hasPassword = await db.Set<User>().AnyAsync(u => u.Id == userId && u.PasswordHash != null && u.Email != null, ct);
        var otherLogins = await db.Set<UserLogin>().CountAsync(l => l.UserId == userId && l.Id != login.Id, ct);
        if (!hasPassword && otherLogins == 0)
        {
            return AuthService.Problem(StatusCodes.Status400BadRequest,
                "Đây là cách đăng nhập duy nhất. Hãy thêm email và đặt mật khẩu trước khi gỡ liên kết.", "last_login_method");
        }

        db.Remove(login);
        audit.Add(userId, AuditActions.LoginUnlinked, "provider", login.Provider, null);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    /// <summary>Đồng ý lại văn bản đã đổi phiên bản (mục 6.7). Chỉ nhận văn bản đang chờ đồng ý.</summary>
    public async Task<IResult> AcceptConsentsAsync(Guid userId, AcceptConsentsRequest body, CancellationToken ct)
    {
        var pending = (await consents.PendingAsync(userId, ct)).Select(p => p.Document).ToHashSet();
        var documents = (body.Documents ?? []).Where(pending.Contains).ToList();
        if (documents.Count > 0)
        {
            await consents.AddAsync(userId, documents, audit, ct);
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    /// <summary>Ảnh đại diện (mục 6.2): cắt vuông, 256 px WebP, đã xoá EXIF. Mỗi lần đổi là một file mới (cache CDN vĩnh viễn).</summary>
    public async Task<IResult> UploadAvatarAsync(Guid userId, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0 || file.Length > MaxAvatarBytes)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Chọn ảnh tối đa 10 MB."] });
        }

        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        byte[] webp;
        try
        {
            webp = await images.ProcessAvatarAsync(bytes, ct);
        }
        catch (InvalidImageException ex)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [ex.Message] });
        }

        var key = $"a/{userId:N}/{Guid.CreateVersion7():N}.webp";
        await storage.PutAsync(key, webp, "image/webp", ct);

        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        var old = user.AvatarUrl;
        user.AvatarUrl = storage.GetPublicUrl(key);
        audit.Add(userId, AuditActions.ProfileChanged, "avatar", old is null ? null : "ảnh cũ", "ảnh mới");
        await db.SaveChangesAsync(ct);
        await DeleteOwnAvatarAsync(old, ct);
        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    public async Task<IResult> DeleteAvatarAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (user.AvatarUrl is { } old)
        {
            user.AvatarUrl = null;
            audit.Add(userId, AuditActions.ProfileChanged, "avatar", "ảnh cũ", null);
            await db.SaveChangesAsync(ct);
            await DeleteOwnAvatarAsync(old, ct);
        }

        return TypedResults.Ok(await me.GetAsync(userId, ct));
    }

    /// <summary>Chỉ xoá file nằm trong kho ảnh của mình (ảnh đại diện cũ có thể là link ngoài).</summary>
    private async Task DeleteOwnAvatarAsync(string? url, CancellationToken ct)
    {
        var prefix = storage.GetPublicUrl(string.Empty);
        if (url is not null && url.StartsWith(prefix, StringComparison.Ordinal) && url.Length > prefix.Length)
        {
            await storage.DeleteAsync([url[prefix.Length..]], ct);
        }
    }

    private static string Bool(bool value) => value ? "on" : "off";
}

public sealed record AuditPage(IReadOnlyList<AuditEntryDto> Items, long? NextBefore);

/// <summary>"Mozilla/5.0 (iPhone; ...) ... Safari" → "Safari trên iPhone". Đủ để người dùng nhận ra thiết bị của mình.</summary>
internal static class DeviceDescriber
{
    public static string? Describe(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return null;
        }

        var ua = userAgent;
        var os = ua switch
        {
            _ when ua.Contains("iPhone") => "iPhone",
            _ when ua.Contains("iPad") => "iPad",
            _ when ua.Contains("Android") => "Android",
            _ when ua.Contains("Windows") => "Windows",
            _ when ua.Contains("Mac OS X") || ua.Contains("Macintosh") => "macOS",
            _ when ua.Contains("Linux") => "Linux",
            _ => null,
        };
        var browser = ua switch
        {
            _ when ua.Contains("Zalo") => "Zalo",
            _ when ua.Contains("FBAN") || ua.Contains("FBAV") => "Facebook",
            _ when ua.Contains("Edg/") => "Edge",
            _ when ua.Contains("OPR/") => "Opera",
            _ when ua.Contains("CocCoc") || ua.Contains("coc_coc") => "Cốc Cốc",
            _ when ua.Contains("SamsungBrowser") => "Samsung Internet",
            _ when ua.Contains("Firefox/") => "Firefox",
            _ when ua.Contains("Chrome/") || ua.Contains("CriOS") => "Chrome",
            _ when ua.Contains("Safari/") => "Safari",
            _ when ua.StartsWith("TuXinh", StringComparison.Ordinal) => "Ứng dụng Tủ Xinh",
            _ => null,
        };

        return (browser, os) switch
        {
            (not null, not null) => $"{browser} trên {os}",
            (not null, null) => browser,
            (null, not null) => os,
            _ => "Thiết bị khác",
        };
    }
}

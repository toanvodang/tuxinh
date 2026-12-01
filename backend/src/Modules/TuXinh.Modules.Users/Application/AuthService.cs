using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuXinh.Modules.Users.Domain;
using TuXinh.Modules.Users.Infrastructure;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Email;

namespace TuXinh.Modules.Users.Application;

/// <summary>Đăng ký, đăng nhập (email + mật khẩu, Facebook, Zalo), phiên + refresh token, xác thực email, quên mật khẩu (mục 6.1).</summary>
internal sealed class AuthService(
    AppDbContext db,
    TokenService tokens,
    AuthCookies cookies,
    SessionValidator sessions,
    ConsentService consents,
    AuditLog audit,
    UsernameGenerator usernames,
    MeQueries me,
    RequestInfo request,
    IEmailQueue email,
    IPasswordHasher<User> hasher,
    IOptions<AuthOptions> options,
    IDataProtectionProvider dataProtection,
    IEnumerable<IExternalLoginProvider> providers,
    TimeProvider clock,
    ILogger<AuthService> logger)
{
    public const string TokenModeHeader = "X-Auth-Mode";
    private const string OAuthCookie = "tx_oauth";
    private const string OAuthCookiePath = "/api/v1/auth/external";
    private static readonly TimeSpan VerifyEmailLifetime = TimeSpan.FromHours(24);
    private static readonly TimeSpan ResetPasswordLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan SignupTicketLifetime = TimeSpan.FromMinutes(30);
    private const int MaxResetEmailsPerHour = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // So mật khẩu với hash giả khi email không tồn tại: thời gian phản hồi như nhau, không dò được email nào đã đăng ký qua đăng nhập.
    private static string? _dummyHash;

    private AuthOptions Options => options.Value;
    private TimeSpan SessionLifetime => TimeSpan.FromDays(Options.SessionDays);

    // ---------------------------------------------------------------- Email + mật khẩu

    public async Task<IResult> RegisterAsync(RegisterRequest body, HttpContext http, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Validation.IsEmail(body.Email))
        {
            errors["email"] = ["Email không hợp lệ."];
        }

        if (Validation.CheckPassword(body.Password) is { } passwordError)
        {
            errors["password"] = [passwordError];
        }

        if (Validation.CheckDisplayName(body.DisplayName) is { } nameError)
        {
            errors["displayName"] = [nameError];
        }

        if (!body.AcceptTerms)
        {
            errors["acceptTerms"] = ["Bạn cần đồng ý Điều khoản sử dụng và Quy chế hoạt động."];
        }

        if (!body.AcceptPrivacy)
        {
            errors["acceptPrivacy"] = ["Bạn cần đồng ý cho phép xử lý dữ liệu cá nhân để tạo tài khoản."];
        }

        var normalized = User.NormalizeEmail(body.Email);
        if (errors.Count == 0 && await db.Set<User>().AnyAsync(u => u.EmailNormalized == normalized, ct))
        {
            errors["email"] = ["Email này đã có tài khoản. Hãy đăng nhập hoặc dùng \"Quên mật khẩu\"."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var now = clock.GetUtcNow();
        var displayName = body.DisplayName.Trim();
        var user = new User(body.Email, displayName, await usernames.GenerateAsync(displayName, ct), now);
        user.PasswordHash = hasher.HashPassword(user, body.Password);
        db.Add(user);
        audit.Add(user.Id, AuditActions.Register, "method", null, "password");
        await consents.AddAsync(user.Id, LegalDocuments.All, audit, ct);
        QueueVerificationEmail(user, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Hai request đăng ký cùng email cùng lúc: unique index chặn bản thứ hai.
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Email này đã có tài khoản."] });
        }

        return await SignInAsync(http, user, "password", ct, StatusCodes.Status201Created);
    }

    public async Task<IResult> LoginAsync(LoginRequest body, HttpContext http, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var normalized = User.NormalizeEmail(body.Email);
        var user = normalized is null ? null : await db.Set<User>().FirstOrDefaultAsync(u => u.EmailNormalized == normalized, ct);

        if (user is null || user.Status == UserStatus.Deleted || user.PasswordHash is null)
        {
            _dummyHash ??= hasher.HashPassword(null!, "dummy-password-1");
            hasher.VerifyHashedPassword(null!, _dummyHash, body.Password ?? string.Empty);
            return InvalidCredentials();
        }

        if (user.IsLockedOut(now))
        {
            var minutes = Math.Max(1, (int)Math.Ceiling((user.LockoutUntil!.Value - now).TotalMinutes));
            return Problem(StatusCodes.Status423Locked, $"Bạn nhập sai mật khẩu nhiều lần. Vui lòng thử lại sau {minutes} phút hoặc đặt lại mật khẩu.", "locked_out");
        }

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, body.Password ?? string.Empty);
        if (result == PasswordVerificationResult.Failed)
        {
            var lockedNow = user.RegisterFailedLogin(now);
            audit.Add(user.Id, lockedNow ? AuditActions.LoginLocked : AuditActions.LoginFailed, "method", null, "password");
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Failed login for user {UserId}{Locked}", user.Id, lockedNow ? " (locked)" : string.Empty);
            return lockedNow
                ? Problem(StatusCodes.Status423Locked, $"Bạn nhập sai mật khẩu {User.MaxFailedLogins} lần. Tài khoản tạm khoá {User.LockoutDuration.TotalMinutes:0} phút.", "locked_out")
                : InvalidCredentials();
        }

        if (user.Status == UserStatus.Locked && user.LockedUntil is { } lockedUntil && lockedUntil <= now)
        {
            user.Unlock(now); // hết hạn khoá nhưng job chưa kịp chạy
        }

        if (user.Status == UserStatus.Locked)
        {
            await db.SaveChangesAsync(ct); // lưu bộ đếm sai mật khẩu đã reset ở trên (nếu có)
            var until = user.LockedUntil is { } u ? $" đến {u.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}" : string.Empty;
            return Problem(StatusCodes.Status403Forbidden,
                $"Tài khoản đã bị khoá{until}. Lý do: {user.LockReason ?? "vi phạm quy chế"}. Liên hệ hỗ trợ nếu bạn cho rằng đây là nhầm lẫn.",
                "account_locked");
        }


        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, body.Password!);
        }

        return await SignInAsync(http, user, "password", ct);
    }

    /// <summary>Tạo phiên mới, trả token (cookie cho web, body cho app mobile) kèm thông tin tài khoản.</summary>
    public async Task<IResult> SignInAsync(HttpContext http, User user, string method, CancellationToken ct, int status = StatusCodes.Status200OK)
    {
        var now = clock.GetUtcNow();
        var (refresh, hash) = TokenService.NewOpaqueToken();
        var session = new UserSession(user.Id, method, hash, now, SessionLifetime, request.Ip, request.UserAgent);
        db.Add(session);
        user.RegisterSuccessfulLogin();
        audit.Add(user.Id, AuditActions.LoginSuccess, "method", null, method);
        await db.SaveChangesAsync(ct);

        var response = Issue(http, user.Id, session, refresh, await me.GetAsync(user.Id, ct));
        return status == StatusCodes.Status201Created ? TypedResults.Created("/api/v1/me", response) : TypedResults.Ok(response);
    }

    /// <summary>
    /// Đổi refresh token lấy cặp token mới (xoay vòng). Dùng lại token cũ sau thời gian ân hạn = bị đánh cắp → thu hồi cả phiên.
    /// </summary>
    public async Task<IResult> RefreshAsync(RefreshRequest? body, HttpContext http, CancellationToken ct)
    {
        var token = body?.RefreshToken is { Length: > 0 } t ? t : http.Request.Cookies[AuthConstants.RefreshCookie];
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return SessionExpired(http);
        }

        var hash = TokenService.Hash(token);
        for (var attempt = 0; ; attempt++)
        {
            var now = clock.GetUtcNow();
            var session = await db.Set<UserSession>().FirstOrDefaultAsync(s => s.TokenHash == hash || s.PreviousTokenHash == hash, ct);
            if (session is null || !session.IsActive(now))
            {
                return SessionExpired(http);
            }

            if (session.TokenHash != hash && session.RotatedAt + UserSession.ReuseGrace < now)
            {
                session.Revoke(now);
                sessions.Forget(session.Id);
                audit.Add(session.UserId, AuditActions.TokenReuse);
                await db.SaveChangesAsync(ct);
                logger.LogWarning("Refresh token reuse detected, session {SessionId} revoked", session.Id);
                return SessionExpired(http);
            }

            var user = await db.Set<User>().AsNoTracking().FirstOrDefaultAsync(u => u.Id == session.UserId, ct);
            if (user is null || user.Status != UserStatus.Active)
            {
                session.Revoke(now);
                sessions.Forget(session.Id);
                await db.SaveChangesAsync(ct);
                return SessionExpired(http);
            }

            var (refresh, newHash) = TokenService.NewOpaqueToken();
            session.Rotate(newHash, now, SessionLifetime, request.Ip);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt == 0)
            {
                // Request khác vừa xoay token của phiên này (2 tab cùng lúc): đọc lại và thử thêm 1 lần, lúc đó token là "cũ trong ân hạn".
                db.ChangeTracker.Clear();
                continue;
            }

            return TypedResults.Ok(Issue(http, user.Id, session, refresh, await me.GetAsync(user.Id, ct)));
        }
    }

    public async Task<IResult> LogoutAsync(HttpContext http, RefreshRequest? body, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        UserSession? session = null;
        if (http.User.SessionId() is { } sessionId)
        {
            session = await db.Set<UserSession>().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        }
        else if ((body?.RefreshToken ?? http.Request.Cookies[AuthConstants.RefreshCookie]) is { Length: > 0 and <= 100 } token)
        {
            var hash = TokenService.Hash(token);
            session = await db.Set<UserSession>().FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        }

        if (session is { RevokedAt: null })
        {
            session.Revoke(now);
            sessions.Forget(session.Id);
            audit.Add(session.UserId, AuditActions.Logout);
            await db.SaveChangesAsync(ct);
        }

        cookies.Clear(http);
        return TypedResults.NoContent();
    }

    // ---------------------------------------------------------------- Xác thực email, quên mật khẩu

    public void QueueVerificationEmail(User user, DateTimeOffset now)
    {
        if (user.Email is null)
        {
            return;
        }

        var (token, hash) = TokenService.NewOpaqueToken();
        db.Add(new UserToken(user.Id, UserTokenPurpose.VerifyEmail, hash, now, VerifyEmailLifetime, JsonSerializer.Serialize(new { email = user.EmailNormalized }, Json)));
        var (subject, html, text) = EmailTemplates.VerifyEmail(user.DisplayName, WebUrl($"/xac-thuc-email?token={token}"));
        email.Enqueue(new EmailMessage(user.Email, subject, html, text));
    }

    public async Task<IResult> ResendVerificationAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (user.Email is null)
        {
            return Problem(StatusCodes.Status400BadRequest, "Tài khoản chưa có email. Hãy thêm email trong trang Tài khoản.", "no_email");
        }

        if (user.EmailVerifiedAt is not null)
        {
            return TypedResults.NoContent();
        }

        var now = clock.GetUtcNow();
        await InvalidateTokensAsync(user.Id, UserTokenPurpose.VerifyEmail, now, ct);
        QueueVerificationEmail(user, now);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    public async Task<IResult> VerifyEmailAsync(TokenRequest body, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var token = await FindTokenAsync(body.Token, UserTokenPurpose.VerifyEmail, ct);
        var user = token?.UserId is { } userId ? await db.Set<User>().FirstOrDefaultAsync(u => u.Id == userId, ct) : null;
        if (token is null || user is null || !token.IsUsable(now))
        {
            return Problem(StatusCodes.Status400BadRequest, "Link xác thực không hợp lệ hoặc đã hết hạn. Hãy gửi lại email xác thực.", "invalid_token");
        }

        // Link gửi cho email cũ không được xác thực email mới (người dùng đã đổi email sau khi nhận link).
        var forEmail = token.Payload is null ? null : JsonDocument.Parse(token.Payload).RootElement.GetProperty("email").GetString();
        if (forEmail != user.EmailNormalized)
        {
            return Problem(StatusCodes.Status400BadRequest, "Link này dành cho email cũ của tài khoản. Hãy gửi lại email xác thực.", "invalid_token");
        }

        token.MarkUsed(now);
        if (user.EmailVerifiedAt is null)
        {
            user.EmailVerifiedAt = now;
            audit.Add(user.Id, AuditActions.EmailVerified, "email", null, user.Email);
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Luôn trả 204 dù email có tồn tại hay không (không cho dò email đã đăng ký).</summary>
    public async Task<IResult> ForgotPasswordAsync(EmailRequest body, CancellationToken ct)
    {
        var normalized = User.NormalizeEmail(body.Email);
        var user = normalized is null ? null
            : await db.Set<User>().FirstOrDefaultAsync(u => u.EmailNormalized == normalized && u.Status == UserStatus.Active, ct);
        if (user?.Email is not null)
        {
            var now = clock.GetUtcNow();
            // Mỗi tài khoản tối đa 3 email đặt lại mật khẩu/giờ: không cho ai đó spam hộp thư người khác qua form này.
            // Vượt thì vẫn trả 204 như bình thường (không để lộ email có tồn tại hay không).
            var sinceHour = now.AddHours(-1);
            if (await db.Set<UserToken>().CountAsync(
                    t => t.UserId == user.Id && t.Purpose == UserTokenPurpose.ResetPassword && t.CreatedAt > sinceHour, ct) >= MaxResetEmailsPerHour)
            {
                logger.LogInformation("Password reset email skipped for user {UserId}: hourly limit reached", user.Id);
                return TypedResults.NoContent();
            }

            await InvalidateTokensAsync(user.Id, UserTokenPurpose.ResetPassword, now, ct);
            var (token, hash) = TokenService.NewOpaqueToken();
            db.Add(new UserToken(user.Id, UserTokenPurpose.ResetPassword, hash, now, ResetPasswordLifetime));
            var (subject, html, text) = EmailTemplates.ResetPassword(user.DisplayName, WebUrl($"/dat-lai-mat-khau?token={token}"));
            email.Enqueue(new EmailMessage(user.Email, subject, html, text));
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.NoContent();
    }

    /// <summary>Đặt mật khẩu mới qua link email; đăng xuất mọi thiết bị (có thể ai đó đã biết mật khẩu cũ).</summary>
    public async Task<IResult> ResetPasswordAsync(ResetPasswordRequest body, CancellationToken ct)
    {
        if (Validation.CheckPassword(body.Password) is { } passwordError)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["password"] = [passwordError] });
        }

        var now = clock.GetUtcNow();
        var token = await FindTokenAsync(body.Token, UserTokenPurpose.ResetPassword, ct);
        var user = token?.UserId is { } userId ? await db.Set<User>().FirstOrDefaultAsync(u => u.Id == userId, ct) : null;
        if (token is null || user is null || !token.IsUsable(now) || user.Status != UserStatus.Active)
        {
            return Problem(StatusCodes.Status400BadRequest, "Link đặt lại mật khẩu không hợp lệ hoặc đã hết hạn. Hãy yêu cầu link mới.", "invalid_token");
        }

        token.MarkUsed(now);
        user.PasswordHash = hasher.HashPassword(user, body.Password);
        user.RegisterSuccessfulLogin();
        // Mở được link trong hộp thư = sở hữu email.
        user.EmailVerifiedAt ??= now;
        audit.Add(user.Id, AuditActions.PasswordReset);
        await RevokeAllSessionsAsync(user.Id, exceptSessionId: null, now, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    public async Task RevokeAllSessionsAsync(Guid userId, Guid? exceptSessionId, DateTimeOffset now, CancellationToken ct)
    {
        var active = await db.Set<UserSession>()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != exceptSessionId)
            .ToListAsync(ct);
        foreach (var session in active)
        {
            session.Revoke(now);
            sessions.Forget(session.Id);
        }
    }

    // ---------------------------------------------------------------- Facebook / Zalo

    public IReadOnlyList<ProviderDto> EnabledProviders() =>
        providers.Where(p => p.IsEnabled).Select(p => new ProviderDto(p.Name, p.Label)).ToList();

    /// <summary>
    /// Bước 1: chuyển trình duyệt sang trang đăng nhập của Facebook/Zalo. mode=link: gắn thêm vào tài khoản đang đăng nhập.
    /// state + PKCE verifier + (khi link) id tài khoản nằm trong cookie đã mã hoá + ký, hạn 10 phút.
    /// </summary>
    public IResult StartExternal(string providerName, string? returnUrl, string? mode, HttpContext http)
    {
        var provider = providers.FirstOrDefault(p => p.Name == providerName && p.IsEnabled);
        if (provider is null)
        {
            return RedirectToWeb("/dang-nhap", "provider_disabled");
        }

        Guid? linkUserId = null;
        if (mode == "link")
        {
            linkUserId = http.User.UserId();
            if (linkUserId is null)
            {
                return RedirectToWeb("/dang-nhap", "login_required");
            }
        }

        var state = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
        var (verifier, challenge) = Pkce.Create();
        var payload = JsonSerializer.Serialize(new OAuthState(provider.Name, state, verifier, SafeReturnUrl(returnUrl), linkUserId), Json);
        http.Response.Cookies.Append(OAuthCookie, Protector().Protect(payload, TimeSpan.FromMinutes(10)),
            cookies.Options(http, OAuthCookiePath, clock.GetUtcNow().AddMinutes(10)));

        return TypedResults.Redirect(provider.BuildAuthorizeUrl(CallbackUrl(http, provider.Name), state, challenge));
    }

    /// <summary>Bước 2: Facebook/Zalo chuyển về đây kèm code. Đăng nhập / liên kết / chuyển sang trang hoàn tất đăng ký.</summary>
    public async Task<IResult> ExternalCallbackAsync(string providerName, string? code, string? state, string? error, HttpContext http, CancellationToken ct)
    {
        var cookie = http.Request.Cookies[OAuthCookie];
        http.Response.Cookies.Delete(OAuthCookie, cookies.Options(http, OAuthCookiePath, null));

        OAuthState? saved = null;
        try
        {
            saved = cookie is null ? null : JsonSerializer.Deserialize<OAuthState>(Protector().Unprotect(cookie), Json);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            saved = null;
        }

        if (saved is null || saved.Provider != providerName || state is null
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(saved.State), Encoding.UTF8.GetBytes(state)))
        {
            return RedirectToWeb("/dang-nhap", "expired");
        }

        var failPath = saved.LinkUserId is null ? "/dang-nhap" : "/tai-khoan";
        if (error is not null || string.IsNullOrEmpty(code))
        {
            return RedirectToWeb(failPath, "cancelled");
        }

        var provider = providers.First(p => p.Name == providerName);
        var identity = await provider.ExchangeAsync(code, CallbackUrl(http, providerName), saved.Verifier, ct);
        if (identity is null)
        {
            return RedirectToWeb(failPath, "provider_error");
        }

        var now = clock.GetUtcNow();
        var existing = await db.Set<UserLogin>().AsNoTracking()
            .FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.Key, ct);

        // Liên kết thêm cách đăng nhập vào tài khoản đang mở (mục 6.1).
        if (saved.LinkUserId is { } linkUserId)
        {
            if (existing is not null)
            {
                return RedirectToWeb("/tai-khoan", existing.UserId == linkUserId ? null : "login_in_use", existing.UserId == linkUserId ? $"linked={provider.Name}" : null);
            }

            if (await db.Set<UserLogin>().AnyAsync(l => l.UserId == linkUserId && l.Provider == identity.Provider, ct))
            {
                return RedirectToWeb("/tai-khoan", "provider_already_linked");
            }

            db.Add(new UserLogin(linkUserId, identity.Provider, identity.Key, identity.Name, now));
            audit.Add(linkUserId, AuditActions.LoginLinked, "provider", null, identity.Provider);
            await db.SaveChangesAsync(ct);
            return RedirectToWeb("/tai-khoan", null, $"linked={provider.Name}");
        }

        User? user = null;
        if (existing is not null)
        {
            user = await db.Set<User>().FirstAsync(u => u.Id == existing.UserId, ct);
        }
        else if (User.NormalizeEmail(identity.Email) is { } normalized
                 && await db.Set<User>().FirstOrDefaultAsync(u => u.EmailNormalized == normalized, ct) is { } byEmail)
        {
            // Chỉ tự gắn khi email của tài khoản có sẵn ĐÃ xác thực. Chưa xác thực thì có thể ai đó đăng ký trước bằng email của người khác
            // để chờ chiếm tài khoản khi chủ thật đăng nhập Facebook.
            if (byEmail.EmailVerifiedAt is null)
            {
                return RedirectToWeb("/dang-nhap", "email_in_use");
            }

            db.Add(new UserLogin(byEmail.Id, identity.Provider, identity.Key, identity.Name, now));
            audit.Add(byEmail.Id, AuditActions.LoginLinked, "provider", null, identity.Provider);
            user = byEmail;
        }

        if (user is not null)
        {
            if (user.Status != UserStatus.Active)
            {
                return RedirectToWeb("/dang-nhap", "account_locked");
            }

            await SignInAsync(http, user, identity.Provider, ct);
            return TypedResults.Redirect(WebUrl(saved.ReturnUrl));
        }

        // Lần đầu: chưa tạo tài khoản cho tới khi người dùng tích đồng ý điều khoản (mục 6.7).
        var (ticket, hash) = TokenService.NewOpaqueToken();
        db.Add(new UserToken(null, UserTokenPurpose.ExternalSignup, hash, now, SignupTicketLifetime, JsonSerializer.Serialize(identity, Json)));
        await db.SaveChangesAsync(ct);
        return TypedResults.Redirect(WebUrl($"/dang-ky/hoan-tat?ticket={ticket}&next={Uri.EscapeDataString(saved.ReturnUrl)}"));
    }

    public async Task<IResult> GetExternalSignupAsync(string ticket, CancellationToken ct)
    {
        var token = await FindTokenAsync(ticket, UserTokenPurpose.ExternalSignup, ct);
        if (token is null || !token.IsUsable(clock.GetUtcNow()))
        {
            return TypedResults.NotFound();
        }

        var identity = JsonSerializer.Deserialize<ExternalIdentity>(token.Payload!, Json)!;
        return TypedResults.Ok(new ExternalSignupInfo(identity.Provider, identity.Name, identity.Email));
    }

    public async Task<IResult> CompleteExternalSignupAsync(ExternalCompleteRequest body, HttpContext http, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (Validation.CheckDisplayName(body.DisplayName) is { } nameError)
        {
            errors["displayName"] = [nameError];
        }

        if (!body.AcceptTerms)
        {
            errors["acceptTerms"] = ["Bạn cần đồng ý Điều khoản sử dụng và Quy chế hoạt động."];
        }

        if (!body.AcceptPrivacy)
        {
            errors["acceptPrivacy"] = ["Bạn cần đồng ý cho phép xử lý dữ liệu cá nhân để tạo tài khoản."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var now = clock.GetUtcNow();
        var token = await FindTokenAsync(body.Ticket, UserTokenPurpose.ExternalSignup, ct);
        if (token is null || !token.IsUsable(now))
        {
            return Problem(StatusCodes.Status400BadRequest, "Phiên đăng ký đã hết hạn. Vui lòng đăng nhập lại bằng Facebook/Zalo.", "invalid_token");
        }

        var identity = JsonSerializer.Deserialize<ExternalIdentity>(token.Payload!, Json)!;
        if (await db.Set<UserLogin>().AnyAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.Key, ct))
        {
            return Problem(StatusCodes.Status409Conflict, "Tài khoản này đã được tạo. Vui lòng đăng nhập lại.", "already_registered");
        }

        // Email từ Facebook đã được Facebook xác thực. Email đã thuộc tài khoản khác thì bỏ, người dùng thêm email sau.
        var normalized = User.NormalizeEmail(identity.Email);
        var emailFree = normalized is not null && !await db.Set<User>().AnyAsync(u => u.EmailNormalized == normalized, ct);
        var displayName = body.DisplayName.Trim();
        var user = new User(emailFree ? identity.Email : null, displayName, await usernames.GenerateAsync(displayName, ct), now);
        if (emailFree)
        {
            user.EmailVerifiedAt = now;
        }

        token.MarkUsed(now);
        db.Add(user);
        db.Add(new UserLogin(user.Id, identity.Provider, identity.Key, identity.Name, now));
        audit.Add(user.Id, AuditActions.Register, "method", null, identity.Provider);
        await consents.AddAsync(user.Id, LegalDocuments.All, audit, ct);
        await db.SaveChangesAsync(ct);

        return await SignInAsync(http, user, identity.Provider, ct, StatusCodes.Status201Created);
    }

    // ---------------------------------------------------------------- Tiện ích

    private AuthResponse Issue(HttpContext http, Guid userId, UserSession session, string refreshToken, MeDto user)
    {
        var (access, expires) = tokens.CreateAccessToken(userId, session.Id);
        http.Response.Headers.CacheControl = "no-store";
        if (http.Request.Headers[TokenModeHeader] == "token")
        {
            return new AuthResponse(user, access, refreshToken, expires);
        }

        cookies.Set(http, access, refreshToken, session.ExpiresAt);
        return new AuthResponse(user);
    }

    private IResult SessionExpired(HttpContext http)
    {
        cookies.Clear(http);
        return Problem(StatusCodes.Status401Unauthorized, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.", "session_expired");
    }

    private async Task<UserToken?> FindTokenAsync(string? token, string purpose, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return null;
        }

        var hash = TokenService.Hash(token);
        return await db.Set<UserToken>().FirstOrDefaultAsync(t => t.TokenHash == hash && t.Purpose == purpose, ct);
    }

    public async Task InvalidateTokensAsync(Guid userId, string purpose, DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.Set<UserToken>().Where(t => t.UserId == userId && t.Purpose == purpose && t.UsedAt == null).ToListAsync(ct);
        open.ForEach(t => t.MarkUsed(now));
    }

    private ITimeLimitedDataProtector Protector() =>
        dataProtection.CreateProtector("TuXinh.Users.OAuthState").ToTimeLimitedDataProtector();

    private string CallbackUrl(HttpContext http, string provider)
    {
        var apiBase = string.IsNullOrWhiteSpace(Options.ApiBaseUrl)
            ? $"{http.Request.Scheme}://{http.Request.Host}"
            : Options.ApiBaseUrl.TrimEnd('/');
        return $"{apiBase}/api/v1/auth/external/{provider}/callback";
    }

    private string WebUrl(string path) => Options.WebBaseUrl.TrimEnd('/') + path;

    private IResult RedirectToWeb(string path, string? errorCode, string? query = null)
    {
        var parts = new List<string>();
        if (errorCode is not null)
        {
            parts.Add($"error={errorCode}");
        }

        if (query is not null)
        {
            parts.Add(query);
        }

        return TypedResults.Redirect(WebUrl(parts.Count == 0 ? path : $"{path}?{string.Join('&', parts)}"));
    }

    /// <summary>Chỉ nhận đường dẫn nội bộ của web ("/tin/abc-1"), chặn chuyển hướng ra trang ngoài ("//evil.com", "https://...").</summary>
    internal static string SafeReturnUrl(string? url) =>
        url is { Length: > 0 and <= 300 } && url[0] == '/' && !url.StartsWith("//", StringComparison.Ordinal)
        && !url.StartsWith("/\\", StringComparison.Ordinal) && !url.Any(char.IsControl)
            ? url
            : "/";

    private static IResult InvalidCredentials() =>
        Problem(StatusCodes.Status401Unauthorized, "Email hoặc mật khẩu không đúng.", "invalid_credentials");

    internal static IResult Problem(int status, string title, string code) =>
        TypedResults.Problem(title: title, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation };

    private sealed record OAuthState(string Provider, string State, string Verifier, string ReturnUrl, Guid? LinkUserId);
}

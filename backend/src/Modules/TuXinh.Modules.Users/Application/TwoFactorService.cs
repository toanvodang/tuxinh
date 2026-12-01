using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QRCoder;
using TuXinh.Modules.Users.Domain;
using TuXinh.Modules.Users.Infrastructure;
using TuXinh.Persistence;
using TuXinh.Persistence.Settings;

namespace TuXinh.Modules.Users.Application;

public sealed record TwoFactorStatusDto(bool Enabled, bool SetupPending, string? AdminRole, bool SessionVerified, DateTimeOffset? VerifiedUntil, int RecoveryCodesLeft);

public sealed record TwoFactorSetupDto(string Secret, string OtpauthUri, string QrDataUrl);

public sealed record EnableTwoFactorRequest(string Code, string? CurrentPassword);

public sealed record VerifyTwoFactorRequest(string Code);

public sealed record RecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);

/// <summary>
/// Xác thực 2 lớp bằng app Authenticator (mục 7.1: bắt buộc với mọi tài khoản quản trị).
/// Cài đặt: tạo bí mật → quét QR → nhập mã đầu tiên + mật khẩu hiện tại → nhận 10 mã khôi phục.
/// Mỗi phiên đăng nhập phải nhập mã một lần (hiệu lực admin.mfa_hours giờ) trước khi vào trang quản trị.
/// </summary>
internal sealed class TwoFactorService(
    AppDbContext db,
    AdminAccess access,
    AuditLog audit,
    IAppSettings settings,
    IPasswordHasher<User> hasher,
    IDataProtectionProvider dataProtection,
    TimeProvider clock,
    ILogger<TwoFactorService> logger)
{
    private const string Issuer = "Tủ Xinh";
    private const int RecoveryCodeCount = 10;
    private const string RecoveryAlphabet = "abcdefghjkmnpqrstuvwxyz23456789"; // bỏ ký tự dễ nhầm: i, l, o, 0, 1

    public async Task<TwoFactorStatusDto> GetStatusAsync(Guid userId, Guid? sessionId, CancellationToken ct)
    {
        var user = await db.Set<User>().AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        var mfaAt = sessionId is null ? null
            : await db.Set<UserSession>().AsNoTracking().Where(s => s.Id == sessionId).Select(s => s.MfaAt).FirstOrDefaultAsync(ct);
        var hours = await settings.GetAsync(SettingKeys.AdminMfaHours, 12, ct);
        var until = mfaAt?.AddHours(Math.Clamp(hours, 1, 168));
        var verified = user.TwoFactorEnabled && until > clock.GetUtcNow();
        return new TwoFactorStatusDto(user.TwoFactorEnabled, user.TotpSecret is not null && !user.TwoFactorEnabled, user.AdminRole,
            verified, verified ? until : null, user.RecoveryCodeHashes.Count);
    }

    public async Task<IResult> SetupAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (user.TwoFactorEnabled)
        {
            return AuthService.Problem(StatusCodes.Status409Conflict, "Xác thực 2 lớp đã được bật.", "mfa_already_enabled");
        }

        var secret = Totp.NewSecret();
        user.BeginTotpSetup(Protector().Protect(secret));
        await db.SaveChangesAsync(ct);

        var uri = Totp.Uri(Issuer, user.Email ?? user.Username, secret);
        using var qr = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(qr).GetGraphic(6);
        // Nhóm 4 ký tự cho dễ gõ tay khi không quét được QR.
        var grouped = string.Join(' ', secret.Chunk(4).Select(c => new string(c)));
        return TypedResults.Ok(new TwoFactorSetupDto(grouped, uri, $"data:image/png;base64,{Convert.ToBase64String(png)}"));
    }

    /// <summary>Xác nhận cài đặt. Đòi mật khẩu hiện tại: ai đó mượn được phiên đăng nhập cũng không tự gắn app của họ vào được.</summary>
    public async Task<IResult> EnableAsync(Guid userId, Guid sessionId, EnableTwoFactorRequest body, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (user.TwoFactorEnabled)
        {
            return AuthService.Problem(StatusCodes.Status409Conflict, "Xác thực 2 lớp đã được bật.", "mfa_already_enabled");
        }

        if (user.TotpSecret is null)
        {
            return AuthService.Problem(StatusCodes.Status409Conflict, "Hãy bắt đầu cài đặt lại.", "mfa_setup_missing");
        }

        if (user.IsLockedOut(now))
        {
            return AuthService.Problem(StatusCodes.Status423Locked, "Bạn nhập sai nhiều lần. Vui lòng thử lại sau ít phút.", "locked_out");
        }

        if (user.PasswordHash is not null
            && hasher.VerifyHashedPassword(user, user.PasswordHash, body.CurrentPassword ?? string.Empty) == PasswordVerificationResult.Failed)
        {
            user.RegisterFailedLogin(now);
            await db.SaveChangesAsync(ct);
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["currentPassword"] = ["Mật khẩu không đúng."] });
        }

        var step = Totp.Verify(Protector().Unprotect(user.TotpSecret), body.Code, now, 0);
        if (step is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["code"] = ["Mã không đúng. Kiểm tra giờ trên điện thoại đã tự động chưa rồi nhập mã mới nhất."],
            });
        }

        var codes = Enumerable.Range(0, RecoveryCodeCount).Select(_ => NewRecoveryCode()).ToList();
        user.EnableTotp(now, step.Value, codes.Select(HashRecovery));
        user.RegisterSuccessfulLogin();
        await MarkSessionAsync(sessionId, now, ct);
        audit.Add(userId, AuditActions.TwoFactorEnabled);
        await db.SaveChangesAsync(ct);
        access.Forget(sessionId);
        return TypedResults.Ok(new RecoveryCodesDto(codes));
    }

    /// <summary>Nhập mã 6 số (hoặc mã khôi phục) để mở khoá trang quản trị cho phiên hiện tại.</summary>
    public async Task<IResult> VerifyAsync(Guid userId, Guid sessionId, VerifyTwoFactorRequest body, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        if (!user.TwoFactorEnabled || user.TotpSecret is null)
        {
            return AuthService.Problem(StatusCodes.Status409Conflict, "Tài khoản chưa bật xác thực 2 lớp.", "mfa_not_enabled");
        }

        if (user.IsLockedOut(now))
        {
            var minutes = Math.Max(1, (int)Math.Ceiling((user.LockoutUntil!.Value - now).TotalMinutes));
            return AuthService.Problem(StatusCodes.Status423Locked, $"Bạn nhập sai nhiều lần. Vui lòng thử lại sau {minutes} phút.", "locked_out");
        }

        var code = body.Code?.Trim() ?? string.Empty;
        var step = Totp.Verify(Protector().Unprotect(user.TotpSecret), code, now, user.TotpLastStep);
        if (step is not null)
        {
            user.MarkTotpUsed(step.Value);
            audit.Add(userId, AuditActions.TwoFactorVerified);
        }
        else if (code.Length is >= 8 and <= 12 && user.UseRecoveryCode(HashRecovery(code)))
        {
            audit.Add(userId, AuditActions.TwoFactorRecoveryUsed, "remaining", null, user.RecoveryCodeHashes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            logger.LogWarning("Recovery code used by user {UserId}", userId);
        }
        else
        {
            var locked = user.RegisterFailedLogin(now);
            audit.Add(userId, AuditActions.TwoFactorFailed);
            await db.SaveChangesAsync(ct);
            return locked
                ? AuthService.Problem(StatusCodes.Status423Locked, $"Bạn nhập sai {User.MaxFailedLogins} lần. Tạm khoá {User.LockoutDuration.TotalMinutes:0} phút.", "locked_out")
                : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["code"] = ["Mã không đúng hoặc đã dùng. Nhập mã mới nhất trong app."] });
        }

        user.RegisterSuccessfulLogin();
        await MarkSessionAsync(sessionId, now, ct);
        await db.SaveChangesAsync(ct);
        access.Forget(sessionId);
        return TypedResults.Ok(await GetStatusAsync(userId, sessionId, ct));
    }

    /// <summary>Tạo bộ mã khôi phục mới (bộ cũ hết hiệu lực). Chỉ làm được khi phiên đã qua 2FA.</summary>
    public async Task<IResult> RegenerateRecoveryCodesAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var status = await GetStatusAsync(userId, sessionId, ct);
        if (!status.SessionVerified)
        {
            return AuthService.Problem(StatusCodes.Status403Forbidden, "Vui lòng nhập mã xác thực 2 lớp trước.", "mfa_required");
        }

        var user = await db.Set<User>().FirstAsync(u => u.Id == userId, ct);
        var codes = Enumerable.Range(0, RecoveryCodeCount).Select(_ => NewRecoveryCode()).ToList();
        user.EnableTotp(user.TotpEnabledAt!.Value, user.TotpLastStep, codes.Select(HashRecovery));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new RecoveryCodesDto(codes));
    }

    private async Task MarkSessionAsync(Guid sessionId, DateTimeOffset now, CancellationToken ct)
    {
        var session = await db.Set<UserSession>().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        session?.MarkMfa(now);
    }

    private IDataProtector Protector() => dataProtection.CreateProtector("TuXinh.Users.Totp.v1");

    private static string NewRecoveryCode()
    {
        var chars = RandomNumberGenerator.GetItems<char>(RecoveryAlphabet, 10);
        return $"{new string(chars, 0, 5)}-{new string(chars, 5, 5)}";
    }

    /// <summary>Không phân biệt hoa thường, bỏ dấu gạch/khoảng trắng người dùng gõ thêm.</summary>
    private static string HashRecovery(string code) =>
        TokenService.Hash(new string(code.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray()));
}

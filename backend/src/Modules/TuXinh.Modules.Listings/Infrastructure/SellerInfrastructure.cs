using System.Net.Http.Json;
using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Storage;

namespace TuXinh.Modules.Listings.Infrastructure;

/// <summary>Captcha khi đăng tin (mục 4.1). Đổi nhà cung cấp = cài interface khác.</summary>
public interface ICaptchaVerifier
{
    /// <summary>True nếu hợp lệ, hoặc server chưa cấu hình captcha (dev).</summary>
    Task<bool> VerifyAsync(string? token, string? ip, CancellationToken ct);
}

public sealed class TurnstileOptions
{
    public const string Section = "Turnstile";

    /// <summary>Secret key của Cloudflare Turnstile. Trống = tắt captcha (máy dev). Site key đặt ở web: NEXT_PUBLIC_TURNSTILE_SITE_KEY.</summary>
    public string? SecretKey { get; set; }
}

/// <summary>
/// Cloudflare Turnstile: loại "ẩn", chỉ hiện thử thách khi nghi ngờ (mục 4.1). Lỗi mạng tới Cloudflare thì cho qua
/// (đã có giới hạn tin/ngày + rate limit) thay vì chặn toàn bộ người bán.
/// </summary>
internal sealed class TurnstileVerifier(IHttpClientFactory http, IOptions<TurnstileOptions> options, ILogger<TurnstileVerifier> logger)
    : ICaptchaVerifier
{
    public async Task<bool> VerifyAsync(string? token, string? ip, CancellationToken ct)
    {
        var secret = options.Value.SecretKey;
        if (string.IsNullOrWhiteSpace(secret))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048)
        {
            return false;
        }

        try
        {
            var form = new Dictionary<string, string> { ["secret"] = secret, ["response"] = token };
            if (ip is not null)
            {
                form["remoteip"] = ip;
            }

            using var response = await http.CreateClient("turnstile")
                .PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", new FormUrlEncodedContent(form), ct);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return body.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Turnstile verification unavailable, allowing request");
            return true;
        }
    }
}

/// <summary>Dọn ảnh đã tải lên nhưng không gắn vào tin nào sau 3 ngày (người dùng bỏ dở form): xoá khỏi kho và DB.</summary>
internal sealed class CleanupOrphanUploadsJob(AppDbContext db, IFileStorage storage, TimeProvider clock, ILogger<CleanupOrphanUploadsJob> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public async Task RunAsync(CancellationToken ct)
    {
        var before = clock.GetUtcNow().AddDays(-3);
        while (true)
        {
            var batch = await db.Set<ListingUpload>()
                .Where(u => u.ListingId == null && u.CreatedAt < before)
                .OrderBy(u => u.CreatedAt)
                .Take(200)
                .ToListAsync(ct);
            if (batch.Count == 0)
            {
                return;
            }

            // Nháp vẫn có thể giữ id ảnh này: mở lại nháp thì ảnh đó báo "không còn tồn tại", người dùng tải lại.
            await storage.DeleteAsync(batch.SelectMany(u => new[] { "sm", "md", "lg" }.Select(s => $"{u.StorageKey}_{s}.webp")).ToList(), ct);
            db.RemoveRange(batch);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Removed {Count} orphan uploads", batch.Count);
        }
    }
}

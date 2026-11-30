using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TuXinh.Modules.Users.Infrastructure;

/// <summary>Danh tính lấy từ mạng xã hội. Email chỉ có khi người dùng cho phép (Facebook), Zalo không trả email.</summary>
public sealed record ExternalIdentity(string Provider, string Key, string? Name, string? Email);

/// <summary>
/// Đăng nhập bằng mạng xã hội theo OAuth 2.0 "authorization code" (trình duyệt chuyển hẳn sang Facebook/Zalo rồi quay về API):
/// chạy được trong trình duyệt tích hợp của Zalo/Facebook (mục 9.2), không cần SDK JavaScript.
/// Thêm nhà cung cấp mới (Google, Apple) = thêm một lớp cài interface này.
/// </summary>
public interface IExternalLoginProvider
{
    string Name { get; }
    string Label { get; }
    bool IsEnabled { get; }

    string BuildAuthorizeUrl(string redirectUri, string state, string codeChallenge);

    /// <summary>Đổi code lấy danh tính. Null nếu code sai/hết hạn hoặc nhà cung cấp lỗi.</summary>
    Task<ExternalIdentity?> ExchangeAsync(string code, string redirectUri, string codeVerifier, CancellationToken ct);
}

internal static class Pkce
{
    public static (string Verifier, string Challenge) Create()
    {
        var verifier = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var challenge = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }
}

/// <summary>Facebook Login (Graph API). Cần App ID + App Secret; quyền public_profile, email.</summary>
internal sealed class FacebookLoginProvider(IHttpClientFactory http, IOptions<AuthOptions> options, ILogger<FacebookLoginProvider> logger)
    : IExternalLoginProvider
{
    private const string Graph = "https://graph.facebook.com/v23.0";

    public string Name => "facebook";
    public string Label => "Facebook";
    public bool IsEnabled => options.Value.Facebook.IsConfigured;

    public string BuildAuthorizeUrl(string redirectUri, string state, string codeChallenge) =>
        "https://www.facebook.com/v23.0/dialog/oauth" + Query(
            ("client_id", options.Value.Facebook.AppId!),
            ("redirect_uri", redirectUri),
            ("state", state),
            ("response_type", "code"),
            ("scope", "public_profile,email"));

    public async Task<ExternalIdentity?> ExchangeAsync(string code, string redirectUri, string codeVerifier, CancellationToken ct)
    {
        var app = options.Value.Facebook;
        var client = http.CreateClient("oauth");
        try
        {
            using var tokenResponse = await client.GetAsync(Graph + "/oauth/access_token" + Query(
                ("client_id", app.AppId!), ("client_secret", app.AppSecret!), ("redirect_uri", redirectUri), ("code", code)), ct);
            if (!tokenResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Facebook token exchange failed: HTTP {Status}", (int)tokenResponse.StatusCode);
                return null;
            }

            var token = (await tokenResponse.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("access_token").GetString()!;

            // appsecret_proof: token bị lộ cũng không gọi Graph API được nếu không có App Secret.
            var proof = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(app.AppSecret!), Encoding.UTF8.GetBytes(token)));
            using var meResponse = await client.GetAsync(Graph + "/me" + Query(
                ("fields", "id,name,email"), ("access_token", token), ("appsecret_proof", proof)), ct);
            if (!meResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Facebook profile request failed: HTTP {Status}", (int)meResponse.StatusCode);
                return null;
            }

            var me = await meResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
            return new ExternalIdentity(Name, me.GetProperty("id").GetString()!, Str(me, "name"), Str(me, "email"));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Facebook login failed");
            return null;
        }
    }

    internal static string Query(params (string Key, string Value)[] pairs) =>
        "?" + string.Join('&', pairs.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));

    internal static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// Đăng nhập Zalo (OAuth v4, bắt buộc PKCE). Cần App ID + Secret Key của ứng dụng Zalo for Developers.
/// Zalo không trả email; id người dùng là id riêng theo ứng dụng.
/// </summary>
internal sealed class ZaloLoginProvider(IHttpClientFactory http, IOptions<AuthOptions> options, ILogger<ZaloLoginProvider> logger)
    : IExternalLoginProvider
{
    public string Name => "zalo";
    public string Label => "Zalo";
    public bool IsEnabled => options.Value.Zalo.IsConfigured;

    public string BuildAuthorizeUrl(string redirectUri, string state, string codeChallenge) =>
        "https://oauth.zaloapp.com/v4/permission" + FacebookLoginProvider.Query(
            ("app_id", options.Value.Zalo.AppId!),
            ("redirect_uri", redirectUri),
            ("code_challenge", codeChallenge),
            ("state", state));

    public async Task<ExternalIdentity?> ExchangeAsync(string code, string redirectUri, string codeVerifier, CancellationToken ct)
    {
        var app = options.Value.Zalo;
        var client = http.CreateClient("oauth");
        try
        {
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, "https://oauth.zaloapp.com/v4/access_token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["app_id"] = app.AppId!,
                    ["code"] = code,
                    ["grant_type"] = "authorization_code",
                    ["code_verifier"] = codeVerifier,
                }),
            };
            tokenRequest.Headers.Add("secret_key", app.AppSecret);
            using var tokenResponse = await client.SendAsync(tokenRequest, ct);
            var tokenJson = await tokenResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
            var token = FacebookLoginProvider.Str(tokenJson, "access_token");
            if (token is null)
            {
                logger.LogWarning("Zalo token exchange failed: {Error}", FacebookLoginProvider.Str(tokenJson, "error_name") ?? tokenResponse.StatusCode.ToString());
                return null;
            }

            using var meRequest = new HttpRequestMessage(HttpMethod.Get, "https://graph.zalo.me/v2.0/me?fields=id,name");
            meRequest.Headers.Add("access_token", token);
            using var meResponse = await client.SendAsync(meRequest, ct);
            var me = await meResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (me.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Number && error.GetInt32() != 0)
            {
                logger.LogWarning("Zalo profile request failed: error {Error}", error.GetInt32().ToString(CultureInfo.InvariantCulture));
                return null;
            }

            var id = me.GetProperty("id");
            var key = id.ValueKind == JsonValueKind.String ? id.GetString()! : id.GetRawText();
            return new ExternalIdentity(Name, key, FacebookLoginProvider.Str(me, "name"), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Zalo login failed");
            return null;
        }
    }
}

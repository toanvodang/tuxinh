namespace TuXinh.SharedKernel.Storage;

/// <summary>
/// Lưu file qua API chuẩn S3: production là Cloudflare R2, máy dev là MinIO.
/// Code nghiệp vụ chỉ biết interface này, đổi nhà cung cấp không sửa module.
/// </summary>
public interface IFileStorage
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken ct);

    Task DeleteAsync(string key, CancellationToken ct);

    /// <summary>URL công khai (qua CDN) của một key.</summary>
    string GetPublicUrl(string key);
}

/// <summary>Cấu hình URL công khai của kho ảnh, đọc từ mục "Storage" trong appsettings.</summary>
public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Ví dụ: https://img.tuxinh.com (custom domain gắn vào bucket R2, có Cloudflare cache).</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;
}

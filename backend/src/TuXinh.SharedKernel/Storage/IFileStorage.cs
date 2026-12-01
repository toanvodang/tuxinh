namespace TuXinh.SharedKernel.Storage;

/// <summary>
/// Lưu file qua API chuẩn S3: production là Cloudflare R2, máy dev là SeaweedFS.
/// Code nghiệp vụ chỉ biết interface này, đổi nhà cung cấp không sửa module.
/// </summary>
public interface IFileStorage
{
    /// <summary>Ghi file công khai, cache vĩnh viễn (key không bao giờ ghi đè nội dung khác).</summary>
    Task PutAsync(string key, ReadOnlyMemory<byte> content, string contentType, CancellationToken ct);

    Task DeleteAsync(IReadOnlyCollection<string> keys, CancellationToken ct);

    /// <summary>URL công khai (qua CDN) của một key.</summary>
    string GetPublicUrl(string key);
}

/// <summary>Cấu hình kho ảnh, mục "Storage" trong appsettings. Bí mật (AccessKey/SecretKey) chỉ đặt trong biến môi trường.</summary>
public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Ví dụ: https://img.tuxinh.com (custom domain gắn vào bucket R2, có Cloudflare cache).</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>Endpoint S3. R2: https://&lt;account-id&gt;.r2.cloudflarestorage.com. Dev: http://localhost:8333 (SeaweedFS).</summary>
    public string ServiceUrl { get; set; } = string.Empty;

    public string Bucket { get; set; } = "tuxinh-images";
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }

    /// <summary>Tự tạo bucket lúc khởi động nếu chưa có (chỉ bật ở dev; production tạo bucket bằng tay trên Cloudflare).</summary>
    public bool CreateBucketOnStartup { get; set; }
}

/// <summary>Ảnh đã làm sạch EXIF và chuyển WebP, sẵn sàng lưu.</summary>
/// <param name="Variants">Hậu tố ("sm", "md", "lg") → nội dung WebP.</param>
/// <param name="PerceptualHash">dHash 64 bit: ảnh giống nhau (kể cả khác cỡ/nén lại) có hash bằng hoặc gần bằng nhau.</param>
public sealed record ProcessedImage(int Width, int Height, long PerceptualHash, IReadOnlyDictionary<string, byte[]> Variants);

public sealed class InvalidImageException(string message) : Exception(message);

/// <summary>Xử lý ảnh người dùng tải lên (mục 4.2): xoay theo EXIF, xoá EXIF/GPS, encode lại, resize 3 cỡ WebP.</summary>
public interface IImageProcessor
{
    /// <exception cref="InvalidImageException">Không phải ảnh hợp lệ / định dạng không hỗ trợ / quá lớn.</exception>
    Task<ProcessedImage> ProcessListingImageAsync(byte[] input, bool watermark, CancellationToken ct);

    /// <summary>Ảnh đại diện: cắt vuông giữa ảnh, 256×256 WebP.</summary>
    Task<byte[]> ProcessAvatarAsync(byte[] input, CancellationToken ct);
}

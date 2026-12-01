using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuXinh.SharedKernel.Storage;

namespace TuXinh.Persistence.Storage;

/// <summary>Lưu file qua API S3 (Cloudflare R2 / SeaweedFS). Một client dùng chung cả ứng dụng (singleton, an toàn đa luồng).</summary>
internal sealed class S3FileStorage : IFileStorage, IDisposable
{
    private readonly StorageOptions _options;
    private readonly AmazonS3Client _client;

    public S3FileStorage(IOptions<StorageOptions> options)
    {
        _options = options.Value;
        var config = new AmazonS3Config
        {
            ServiceURL = _options.ServiceUrl,
            ForcePathStyle = true,
            AuthenticationRegion = "auto",
            // SDK mới mặc định gửi checksum CRC32 cho mọi request; R2/SeaweedFS chưa hỗ trợ đầy đủ → chỉ gửi khi bắt buộc.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            Timeout = TimeSpan.FromSeconds(30),
            MaxErrorRetry = 3,
        };
        AWSCredentials credentials = string.IsNullOrEmpty(_options.AccessKey)
            ? new AnonymousAWSCredentials()
            : new BasicAWSCredentials(_options.AccessKey, _options.SecretKey);
        _client = new AmazonS3Client(credentials, config);
    }

    public async Task PutAsync(string key, ReadOnlyMemory<byte> content, string contentType, CancellationToken ct)
    {
        using var stream = new MemoryStream(content.ToArray(), writable: false);
        var request = new PutObjectRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            InputStream = stream,
            ContentType = contentType,
            // R2 không nhận kiểu ký "streaming" của SDK: ký cả nội dung (file nhỏ, đã có sẵn trong RAM).
            DisablePayloadSigning = true,
            AutoCloseStream = false,
        };
        // Key không bao giờ bị ghi đè bằng nội dung khác → CDN và trình duyệt cache vĩnh viễn.
        request.Headers.CacheControl = "public, max-age=31536000, immutable";
        await _client.PutObjectAsync(request, ct);
    }

    public async Task DeleteAsync(IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        foreach (var chunk in keys.Chunk(1000))
        {
            await _client.DeleteObjectsAsync(new DeleteObjectsRequest
            {
                BucketName = _options.Bucket,
                Objects = chunk.Select(k => new KeyVersion { Key = k }).ToList(),
                Quiet = true,
            }, ct);
        }
    }

    public string GetPublicUrl(string key) => $"{_options.PublicBaseUrl.TrimEnd('/')}/{key}";

    public async Task EnsureBucketAsync(CancellationToken ct)
    {
        try
        {
            await _client.PutBucketAsync(new PutBucketRequest { BucketName = _options.Bucket }, ct);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
        {
        }
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>Máy dev: tạo bucket lúc khởi động (Storage:CreateBucketOnStartup). Lỗi kho ảnh không chặn API khởi động.</summary>
internal sealed class StorageBucketInitializer(S3FileStorage storage, IOptions<StorageOptions> options, ILogger<StorageBucketInitializer> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.CreateBucketOnStartup)
        {
            return;
        }

        try
        {
            await storage.EnsureBucketAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is AmazonServiceException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không tạo được bucket ảnh {Bucket} — kho S3 (SeaweedFS) đã chạy chưa?", options.Value.Bucket);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

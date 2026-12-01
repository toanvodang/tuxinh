using System.Text;
using Microsoft.Extensions.Logging;
using NetVips;
using TuXinh.SharedKernel.Storage;

namespace TuXinh.Persistence.Storage;

/// <summary>
/// Xử lý ảnh bằng libvips (mục 4.2). Ảnh được encode lại từ điểm ảnh nên EXIF/GPS, ICC, XMP... đều bị bỏ.
/// libvips giải mã thu nhỏ ngay lúc đọc (shrink-on-load) nên ảnh 12 MP chỉ tốn vài chục MB RAM.
/// Giới hạn số ảnh xử lý đồng thời để vài người tải ảnh cùng lúc không chiếm hết CPU của API.
/// </summary>
internal sealed class VipsImageProcessor : IImageProcessor
{
    /// <summary>Cạnh ngang ~300 / ~800 / ~1200 px (thẻ tin, trang chi tiết, phóng to).</summary>
    public static readonly (string Suffix, int Width)[] Sizes = [("sm", 300), ("md", 800), ("lg", 1200)];

    private const long MaxPixels = 50_000_000; // chặn "bom ảnh" (file nhỏ nhưng giải nén ra hàng tỷ điểm ảnh)
    private const int Quality = 80;

    private static readonly HashSet<string> AllowedLoaders = ["jpegload_buffer", "pngload_buffer", "webpload_buffer", "heifload_buffer"];
    private static readonly SemaphoreSlim Gate = new(Math.Max(1, Environment.ProcessorCount / 2));

    // Logo móc treo đồ (cùng hình logo web), chỉ có nét vẽ, không chữ: không phụ thuộc font trên server.
    private const string WatermarkSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="{0}" height="{0}" viewBox="0 0 24 24" fill="none" stroke="white"
             stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" opacity="0.55">
          <path d="M9.5 6.5a2.5 2.5 0 1 1 3.6 2.24c-.66.33-1.1 1-1.1 1.74V11"/>
          <path d="M12 11 2.6 17.6c-.8.56-.4 1.9.6 1.9h17.6c1 0 1.4-1.34.6-1.9L12 11Z"/>
        </svg>
        """;

    private readonly ILogger<VipsImageProcessor> _logger;

    public VipsImageProcessor(ILogger<VipsImageProcessor> logger)
    {
        _logger = logger;
        // Không giữ cache thao tác giữa các ảnh khác nhau (chỉ tốn RAM, không lợi gì).
        Cache.Max = 0;
    }

    public async Task<ProcessedImage> ProcessListingImageAsync(byte[] input, bool watermark, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            return await Task.Run(() => ProcessListing(input, watermark), ct);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<byte[]> ProcessAvatarAsync(byte[] input, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                Validate(input);
                using var square = Image.ThumbnailBuffer(input, 256, height: 256, crop: Enums.Interesting.Centre, size: Enums.Size.Both);
                using var srgb = ToSrgb(square);
                return srgb.WebpsaveBuffer(q: Quality, keep: Enums.ForeignKeep.None);
            }, ct);
        }
        finally
        {
            Gate.Release();
        }
    }

    private ProcessedImage ProcessListing(byte[] input, bool watermark)
    {
        Validate(input);
        var variants = new Dictionary<string, byte[]>();
        int width = 0, height = 0;
        foreach (var (suffix, targetWidth) in Sizes)
        {
            // Giới hạn theo chiều ngang, chiều dọc tối đa gấp đôi (ảnh dọc 3:4 của quần áo vừa khít). Ảnh nhỏ hơn thì giữ nguyên, không phóng to.
            using var resized = Image.ThumbnailBuffer(input, targetWidth, height: targetWidth * 2, size: Enums.Size.Down);
            using var srgb = ToSrgb(resized);
            using var final = watermark && suffix != "sm" ? AddWatermark(srgb) : srgb.Copy();
            variants[suffix] = final.WebpsaveBuffer(q: Quality, keep: Enums.ForeignKeep.None, smartSubsample: true);
            if (suffix == "lg")
            {
                (width, height) = (final.Width, final.Height);
            }
        }

        return new ProcessedImage(width, height, PerceptualHash(input), variants);
    }

    private static void Validate(byte[] input)
    {
        Image header;
        try
        {
            // Chỉ đọc phần đầu file (kích thước, định dạng), chưa giải mã điểm ảnh.
            header = Image.NewFromBuffer(input, access: Enums.Access.Sequential);
        }
        catch (VipsException)
        {
            throw new InvalidImageException("File không phải ảnh hoặc ảnh bị hỏng.");
        }

        using (header)
        {
            var loader = header.Contains("vips-loader") ? header.Get("vips-loader") as string : null;
            if (loader is null || !AllowedLoaders.Contains(loader))
            {
                throw new InvalidImageException("Chỉ nhận ảnh JPG, PNG, WebP hoặc HEIC.");
            }

            if ((long)header.Width * header.Height > MaxPixels)
            {
                throw new InvalidImageException("Ảnh có độ phân giải quá lớn.");
            }

            if (header.Width < 200 || header.Height < 200)
            {
                throw new InvalidImageException("Ảnh quá nhỏ (tối thiểu 200×200 px).");
            }
        }
    }

    private static Image ToSrgb(Image image) =>
        image.Interpretation == Enums.Interpretation.Srgb ? image.Copy() : image.Colourspace(Enums.Interpretation.Srgb);

    /// <summary>Logo mờ góc dưới phải, rộng ~10% ảnh (bật/tắt bằng cấu hình listing.watermark).</summary>
    private Image AddWatermark(Image image)
    {
        try
        {
            var size = Math.Max(24, image.Width / 10);
            var margin = Math.Max(8, image.Width / 40);
            using var logo = Image.NewFromBuffer(Encoding.UTF8.GetBytes(WatermarkSvg.Replace("{0}", size.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            using var withAlpha = image.HasAlpha() ? image.Copy() : image.Bandjoin(255);
            using var composed = withAlpha.Composite2(logo, Enums.BlendMode.Over,
                x: image.Width - size - margin, y: image.Height - size - margin);
            return image.HasAlpha() ? composed.Copy() : composed.ExtractBand(0, n: 3);
        }
        catch (VipsException ex)
        {
            // Thiếu bộ đọc SVG trên server: bỏ logo chứ không làm hỏng việc đăng tin.
            _logger.LogWarning(ex, "Watermark failed, image saved without it");
            return image.Copy();
        }
    }

    /// <summary>dHash: thu nhỏ 9×8 xám, so từng cặp điểm ảnh cạnh nhau → 64 bit. Khác cỡ / nén lại / đổi sáng nhẹ vẫn gần như giữ nguyên.</summary>
    private static long PerceptualHash(byte[] input)
    {
        using var small = Image.ThumbnailBuffer(input, 9, height: 8, size: Enums.Size.Force);
        using var grey = small.Colourspace(Enums.Interpretation.Bw);
        using var band = grey.ExtractBand(0);
        using var bytes = band.Cast(Enums.BandFormat.Uchar);
        var px = bytes.WriteToMemory();
        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++, bit++)
            {
                if (px[(y * 9) + x] > px[(y * 9) + x + 1])
                {
                    hash |= 1UL << bit;
                }
            }
        }

        return unchecked((long)hash);
    }
}

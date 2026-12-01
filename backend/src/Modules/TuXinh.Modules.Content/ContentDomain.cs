using Microsoft.EntityFrameworkCore;
using TuXinh.Persistence;

namespace TuXinh.Modules.Content;

/// <summary>
/// Trang tĩnh (Điều khoản, Quy chế, Chính sách bảo mật, Hỗ trợ...) có quản lý phiên bản (mục 7.2).
/// Văn bản pháp lý (<see cref="LegalDocument"/> khác null) gắn với phiên bản đồng ý của người dùng (mục 6.7).
/// </summary>
public sealed class Page
{
    private Page() { }

    public Page(string slug, string title, string? legalDocument, DateTimeOffset now)
    {
        Slug = slug;
        Title = title;
        LegalDocument = legalDocument;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>Đường dẫn trên web: /{slug}. Không đổi.</summary>
    public string Slug { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    /// <summary>"terms" | "rules" | "privacy" — văn bản người dùng phải đồng ý. Null: trang thường.</summary>
    public string? LegalDocument { get; private set; }

    public int CurrentVersion { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void Publish(int version, string title, DateTimeOffset now)
    {
        CurrentVersion = version;
        Title = title;
        UpdatedAt = now;
    }
}

/// <summary>Một phiên bản đã đăng của trang. Không sửa/xoá: muốn đổi thì đăng phiên bản mới.</summary>
public sealed class PageVersion
{
    private PageVersion() { }

    public PageVersion(Guid pageId, int version, string title, string body, string? changeNote, string? consentVersion, Guid publishedBy, DateTimeOffset now)
    {
        PageId = pageId;
        Version = version;
        Title = title;
        Body = body;
        ChangeNote = changeNote;
        ConsentVersion = consentVersion;
        PublishedBy = publishedBy;
        PublishedAt = now;
    }

    public long Id { get; private set; }
    public Guid PageId { get; private set; }
    public int Version { get; private set; }
    public string Title { get; private set; } = string.Empty;

    /// <summary>Chữ thuần + đánh dấu tối giản: "# Tiêu đề", "## Mục", "- gạch đầu dòng", dòng trống = đoạn mới. Không HTML.</summary>
    public string Body { get; private set; } = string.Empty;

    public string? ChangeNote { get; private set; }

    /// <summary>Văn bản pháp lý: phiên bản đồng ý tương ứng (bằng số phiên bản nếu bắt đồng ý lại, giữ bản cũ nếu chỉ sửa lỗi chính tả).</summary>
    public string? ConsentVersion { get; private set; }

    public Guid PublishedBy { get; private set; }
    public DateTimeOffset PublishedAt { get; private set; }
}

/// <summary>Banner hẹn giờ hiển thị (mục 7.2). Ảnh đã xử lý (WebP 3 cỡ) nằm trên kho ảnh.</summary>
public sealed class Banner
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Title { get; set; } = string.Empty;
    public string ImageKey { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Đường dẫn nội bộ ("/c/dam") hoặc https://... Null: không bấm được.</summary>
    public string? LinkUrl { get; set; }

    /// <summary>Vị trí hiển thị: "home_top" (đầu trang chủ).</summary>
    public string Placement { get; set; } = "home_top";

    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Mục menu do biên tập sửa (header: link phụ cạnh danh mục; footer: link chân trang).</summary>
public sealed class MenuItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>"header" | "footer".</summary>
    public string Location { get; set; } = "footer";

    public string Label { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

internal sealed class ContentModelContributor : IModelContributor
{
    public const string Schema = "content";

    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Page>(b =>
        {
            b.ToTable("pages", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Slug).HasMaxLength(60);
            b.HasIndex(x => x.Slug).IsUnique();
            b.Property(x => x.Title).HasMaxLength(150);
            b.Property(x => x.LegalDocument).HasMaxLength(20);
            b.HasIndex(x => x.LegalDocument).IsUnique().HasFilter("legal_document IS NOT NULL");
        });

        modelBuilder.Entity<PageVersion>(b =>
        {
            b.ToTable("page_versions", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.Property(x => x.Title).HasMaxLength(150);
            b.Property(x => x.Body).HasMaxLength(100_000);
            b.Property(x => x.ChangeNote).HasMaxLength(500);
            b.Property(x => x.ConsentVersion).HasMaxLength(20);
            b.HasIndex(x => new { x.PageId, x.Version }).IsUnique();
            b.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Banner>(b =>
        {
            b.ToTable("banners", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Title).HasMaxLength(150);
            b.Property(x => x.ImageKey).HasMaxLength(200);
            b.Property(x => x.LinkUrl).HasMaxLength(500);
            b.Property(x => x.Placement).HasMaxLength(30);
            b.HasIndex(x => new { x.Placement, x.SortOrder });
        });

        modelBuilder.Entity<MenuItem>(b =>
        {
            b.ToTable("menu_items", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Location).HasMaxLength(20);
            b.Property(x => x.Label).HasMaxLength(60);
            b.Property(x => x.Url).HasMaxLength(500);
            b.HasIndex(x => new { x.Location, x.SortOrder });
        });
    }
}

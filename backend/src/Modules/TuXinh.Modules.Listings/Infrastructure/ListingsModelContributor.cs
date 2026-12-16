using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Persistence;

namespace TuXinh.Modules.Listings.Infrastructure;

internal sealed class ListingsModelContributor : IModelContributor
{
    public const string Schema = "listings";

    // Index một phần chỉ chứa tin đang hiển thị: nhỏ, nóng trong RAM dù bảng có hàng triệu tin đã bán/hết hạn.
    private const string ActiveOnly = "status = 'Active'";

    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Listing>(b =>
        {
            b.ToTable("listings", Schema, t =>
            {
                t.HasCheckConstraint("ck_listings_price", "price >= 0 AND price <= 1000000000");
                t.HasCheckConstraint("ck_listings_title_len", "char_length(title) BETWEEN 5 AND 120");
                t.HasCheckConstraint("ck_listings_desc_len", "char_length(description) <= 5000");
                t.HasCheckConstraint("ck_listings_youtube", "youtube_id IS NULL OR youtube_id ~ '^[A-Za-z0-9_-]{11}$'");
            });
            b.HasKey(x => x.Id);
            b.Ignore(x => x.DomainEvents);

            b.Property(x => x.Seq).UseIdentityAlwaysColumn();
            b.HasIndex(x => x.Seq).IsUnique();

            b.Property(x => x.Title).HasMaxLength(120);
            b.Property(x => x.Slug).HasMaxLength(100);
            b.Property(x => x.Description).HasMaxLength(5000);
            b.Property(x => x.Attributes).HasColumnType("jsonb");
            b.Property(x => x.ProvinceCode).HasMaxLength(50);
            b.Property(x => x.WardCode).HasMaxLength(80);
            b.Property(x => x.Location).HasColumnType("geography (point, 4326)");
            b.Property(x => x.YoutubeId).HasMaxLength(11);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.StatusReason).HasMaxLength(500);
            b.Property(x => x.HoldReason).HasMaxLength(20);
            b.Property(x => x.ReviewFlags).HasDefaultValueSql("'{}'::text[]");
            // Cột smallint (enum bit): lọc "giao một trong các hình thức" = (delivery & mask) <> 0. Tin cũ = 0.
            b.Property(x => x.ShippingFee).HasConversion<string>().HasMaxLength(20);
            // Hàng chờ duyệt (cũ trước) và danh sách tạm ẩn: index một phần, nhỏ.
            b.HasIndex(x => new { x.UpdatedAt, x.Seq }).HasFilter("status = 'Pending'").HasDatabaseName("ix_listings_pending");
            b.HasIndex(x => x.SellerId).HasFilter("status = 'Suspended'").HasDatabaseName("ix_listings_suspended");

            b.HasMany(x => x.Images).WithOne().HasForeignKey(i => i.ListingId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Images).UsePropertyAccessMode(PropertyAccessMode.Field);

            // Phân trang keyset: (bumped_at DESC, seq DESC) cho "mới làm mới".
            b.HasIndex(x => new { x.BumpedAt, x.Seq }).IsDescending(true, true).HasFilter(ActiveOnly)
                .HasDatabaseName("ix_listings_feed");
            b.HasIndex(x => new { x.CategoryId, x.BumpedAt, x.Seq }).IsDescending(false, true, true).HasFilter(ActiveOnly)
                .HasDatabaseName("ix_listings_category_feed");
            b.HasIndex(x => new { x.ProvinceCode, x.BumpedAt, x.Seq }).IsDescending(false, true, true).HasFilter(ActiveOnly)
                .HasDatabaseName("ix_listings_province_feed");
            b.HasIndex(x => new { x.Price, x.Seq }).HasFilter(ActiveOnly).HasDatabaseName("ix_listings_price");
            b.HasIndex(x => new { x.SellerId, x.Status, x.UpdatedAt }).HasDatabaseName("ix_listings_seller");
            b.HasIndex(x => x.ExpiresAt).HasFilter(ActiveOnly).HasDatabaseName("ix_listings_expiry");

            // Lọc thuộc tính bằng @> (JSONB containment) — jsonb_path_ops nhỏ và nhanh hơn GIN mặc định.
            b.HasIndex(x => x.Attributes).HasMethod("gin").HasOperators("jsonb_path_ops").HasFilter(ActiveOnly)
                .HasDatabaseName("ix_listings_attributes");

            // Tìm từ khoá: ILIKE '%...%' và similarity() đều dùng được index trigram.
            b.HasIndex(x => x.SearchText).HasMethod("gin").HasOperators("gin_trgm_ops").HasFilter(ActiveOnly)
                .HasDatabaseName("ix_listings_search_trgm");

            // Lọc bán kính (ST_DWithin) và sắp theo khoảng cách (PostGIS).
            b.HasIndex(x => x.Location).HasMethod("gist").HasFilter(ActiveOnly).HasDatabaseName("ix_listings_location");
        });

        modelBuilder.Entity<ListingImage>(b =>
        {
            b.ToTable("listing_images", Schema);
            b.HasKey(x => x.Id);
            // Id = Id lượt tải lên, luôn gán ở code. Không khai báo thì EF coi ảnh mới thêm lúc SỬA tin là dòng đã có
            // (khoá đã có giá trị) → UPDATE 0 dòng → DbUpdateConcurrencyException.
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.StorageKey).HasMaxLength(200);
            b.HasIndex(x => new { x.ListingId, x.SortOrder });
        });

        modelBuilder.Entity<ListingUpload>(b =>
        {
            b.ToTable("uploads", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.StorageKey).HasMaxLength(200);
            b.HasIndex(x => new { x.OwnerId, x.CreatedAt });
            // Job dọn ảnh không được dùng: chỉ quét ảnh chưa gắn tin.
            b.HasIndex(x => x.CreatedAt).HasFilter("listing_id IS NULL").HasDatabaseName("ix_uploads_orphans");
        });

        modelBuilder.Entity<ListingDraft>(b =>
        {
            b.ToTable("drafts", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Data).HasColumnType("jsonb");
            // Mỗi người: 1 nháp tin mới (listing_id NULL) + 1 nháp cho mỗi tin đang sửa.
            b.HasIndex(x => new { x.OwnerId, x.ListingId }).IsUnique().AreNullsDistinct(false);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ListingVersion>(b =>
        {
            b.ToTable("listing_versions", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.Property(x => x.Action).HasMaxLength(20);
            b.Property(x => x.Snapshot).HasColumnType("jsonb");
            b.HasIndex(x => new { x.ListingId, x.Version }).IsUnique();
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ListingCommitment>(b =>
        {
            b.ToTable("listing_commitments", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.Property(x => x.CommitmentVersion).HasMaxLength(20);
            b.Property(x => x.Ip).HasMaxLength(45);
            b.Property(x => x.UserAgent).HasMaxLength(300);
            b.HasIndex(x => x.ListingId);
            // Bằng chứng pháp lý: không xoá dây chuyền.
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ListingBump>(b =>
        {
            b.ToTable("listing_bumps", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.HasIndex(x => new { x.UserId, x.At });
            b.HasIndex(x => new { x.ListingId, x.At });
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ListingActivityHourly>(b =>
        {
            b.ToTable("listing_activity_hourly", Schema);
            b.HasKey(x => new { x.ListingId, x.HourStart });
            b.HasIndex(x => x.HourStart);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ListingFavorite>(b =>
        {
            b.ToTable("listing_favorites", Schema);
            // Khoá (user, listing); "tin đã lưu của tôi" mới nhất trước dùng index phụ bên dưới.
            b.HasKey(x => new { x.UserId, x.ListingId });
            b.HasIndex(x => new { x.UserId, x.CreatedAt }).IsDescending(false, true);
            // Tin đã bán / giảm giá → tìm người đã lưu.
            b.HasIndex(x => x.ListingId);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HomePin>(b =>
        {
            b.ToTable("home_pins", Schema);
            b.HasKey(x => x.ListingId);
            b.HasOne<Listing>().WithOne().HasForeignKey<HomePin>(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BannedKeyword>(b =>
        {
            b.ToTable("banned_keywords", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Phrase).HasMaxLength(100);
            b.Property(x => x.Normalized).HasMaxLength(100);
            b.HasIndex(x => x.Normalized).IsUnique();
            b.Property(x => x.Severity).HasMaxLength(10);
            b.Property(x => x.Note).HasMaxLength(200);
        });

        modelBuilder.Entity<ListingReport>(b =>
        {
            b.ToTable("reports", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Reason).HasMaxLength(30);
            b.Property(x => x.Note).HasMaxLength(500);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.Resolution).HasMaxLength(500);
            b.Property(x => x.Ip).HasMaxLength(45);
            // Mỗi người chỉ có 1 báo cáo đang mở cho mỗi tin / mỗi người bán (báo cáo lại sau khi đã xử lý thì được).
            b.HasIndex(x => new { x.ReporterId, x.ListingId }).IsUnique().AreNullsDistinct(false)
                .HasFilter("status = 'Open' AND listing_id IS NOT NULL").HasDatabaseName("ux_reports_open_listing");
            b.HasIndex(x => new { x.ReporterId, x.SellerId }).IsUnique()
                .HasFilter("status = 'Open' AND listing_id IS NULL").HasDatabaseName("ux_reports_open_seller");
            b.HasIndex(x => new { x.Status, x.CreatedAt });
            b.HasIndex(x => new { x.ListingId, x.Status });
            b.HasIndex(x => new { x.SellerId, x.CreatedAt });
            b.HasIndex(x => new { x.ReporterId, x.CreatedAt });
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SiteVisitHourly>(b =>
        {
            b.ToTable("site_visits_hourly", Schema);
            b.HasKey(x => x.HourStart);
        });

        modelBuilder.Entity<SearchTermDaily>(b =>
        {
            b.ToTable("search_terms_daily", Schema);
            b.HasKey(x => new { x.Day, x.TermKey });
            b.Property(x => x.TermKey).HasMaxLength(80);
            b.Property(x => x.Term).HasMaxLength(80);
        });

        modelBuilder.Entity<SavedSearch>(b =>
        {
            b.ToTable("saved_searches", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.Property(x => x.Name).HasMaxLength(80);
            b.Property(x => x.WebUrl).HasMaxLength(600);
            b.Property(x => x.ApiQuery).HasMaxLength(1000);
            b.HasIndex(x => new { x.UserId, x.ApiQuery }).IsUnique().HasDatabaseName("ux_saved_searches_user_query");
            // Job thông báo chỉ quét tìm kiếm còn bật thông báo.
            b.HasIndex(x => x.CheckedAt).HasFilter("notify").HasDatabaseName("ix_saved_searches_notify");
        });
    }
}

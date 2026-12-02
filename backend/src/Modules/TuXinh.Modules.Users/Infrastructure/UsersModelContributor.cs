using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;

namespace TuXinh.Modules.Users.Infrastructure;

internal sealed class UsersModelContributor : IModelContributor
{
    public const string Schema = "users";

    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(b =>
        {
            b.ToTable("users", Schema);
            b.HasKey(x => x.Id);
            b.Ignore(x => x.DomainEvents);
            b.Property(x => x.Email).HasMaxLength(254);
            b.Property(x => x.EmailNormalized).HasMaxLength(254);
            // NULL không đụng nhau trong unique index của PostgreSQL: nhiều tài khoản Zalo không có email vẫn hợp lệ.
            b.HasIndex(x => x.EmailNormalized).IsUnique();
            b.Property(x => x.PasswordHash).HasMaxLength(200);
            b.Property(x => x.DisplayName).HasMaxLength(60);
            b.Property(x => x.Username).HasMaxLength(40);
            b.HasIndex(x => x.Username).IsUnique();
            b.Property(x => x.AvatarUrl).HasMaxLength(500);
            b.Property(x => x.Bio).HasMaxLength(500);
            b.Property(x => x.Phone).HasMaxLength(20);
            b.Property(x => x.ZaloUrl).HasMaxLength(200);
            b.Property(x => x.ProvinceCode).HasMaxLength(50);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.EmailOnFollowedSeller).HasDefaultValue(true);
            b.Property(x => x.EmailOnFavoriteChange).HasDefaultValue(true);
            b.Property(x => x.EmailOnSavedSearch).HasDefaultValue(true);
            b.Property(x => x.EmailOnListingStatus).HasDefaultValue(true);
            b.Property(x => x.LockReason).HasMaxLength(500);
            b.Property(x => x.AdminRole).HasMaxLength(20);
            b.Property(x => x.TotpSecret).HasMaxLength(500);
            b.Property(x => x.RecoveryCodeHashes).HasDefaultValueSql("'{}'::text[]");
            b.Ignore(x => x.TwoFactorEnabled);
            // Danh sách tài khoản quản trị (ít dòng) và job tự mở khoá khi hết hạn.
            b.HasIndex(x => x.AdminRole).HasFilter("admin_role IS NOT NULL");
            b.HasIndex(x => x.LockedUntil).HasFilter("status = 'Locked' AND locked_until IS NOT NULL");
        });

        modelBuilder.Entity<UserLogin>(b =>
        {
            b.ToTable("user_logins", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Provider).HasMaxLength(20);
            b.Property(x => x.ProviderKey).HasMaxLength(100);
            b.Property(x => x.ProviderName).HasMaxLength(100);
            b.HasIndex(x => new { x.Provider, x.ProviderKey }).IsUnique();
            b.HasIndex(x => new { x.UserId, x.Provider }).IsUnique(); // mỗi tài khoản 1 Facebook, 1 Zalo
            b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserSession>(b =>
        {
            b.ToTable("user_sessions", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Method).HasMaxLength(20);
            b.Property(x => x.TokenHash).HasMaxLength(64);
            b.Property(x => x.PreviousTokenHash).HasMaxLength(64);
            b.Property(x => x.Ip).HasMaxLength(45);
            b.Property(x => x.UserAgent).HasMaxLength(300);
            // Cột hệ thống xmin của PostgreSQL làm concurrency token: 2 tab cùng làm mới token → 1 bản ghi thắng,
            // bản kia nhận DbUpdateConcurrencyException và thử lại (AuthService.RefreshAsync). Không tạo cột mới.
            b.Property<uint>("xmin").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasIndex(x => x.PreviousTokenHash);
            b.HasIndex(x => new { x.UserId, x.RevokedAt });
            b.HasIndex(x => x.ExpiresAt);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserToken>(b =>
        {
            b.ToTable("user_tokens", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Purpose).HasMaxLength(30);
            b.Property(x => x.TokenHash).HasMaxLength(64);
            b.Property(x => x.Payload).HasColumnType("jsonb");
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasIndex(x => new { x.UserId, x.Purpose });
            b.HasIndex(x => x.ExpiresAt);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserConsent>(b =>
        {
            b.ToTable("user_consents", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Document).HasMaxLength(20);
            b.Property(x => x.Version).HasMaxLength(20);
            b.Property(x => x.Ip).HasMaxLength(45);
            b.Property(x => x.UserAgent).HasMaxLength(300);
            b.HasIndex(x => new { x.UserId, x.Document, x.Version });
            // Bằng chứng phải giữ theo luật kể cả khi xoá tài khoản (mục 6.7): không xoá dây chuyền.
            b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserAuditEntry>(b =>
        {
            b.ToTable("user_audit_log", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.Property(x => x.Action).HasMaxLength(40);
            b.Property(x => x.Field).HasMaxLength(40);
            b.Property(x => x.OldValue).HasMaxLength(500);
            b.Property(x => x.NewValue).HasMaxLength(500);
            b.Property(x => x.Ip).HasMaxLength(45);
            b.Property(x => x.UserAgent).HasMaxLength(300);
            b.HasIndex(x => new { x.UserId, x.At }).IsDescending(false, true);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserFollow>(b =>
        {
            b.ToTable("user_follows", Schema);
            b.HasKey(x => new { x.FollowerId, x.SellerId });
            // Người bán đăng tin mới → lấy danh sách người theo dõi.
            b.HasIndex(x => x.SellerId);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.FollowerId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserBlock>(b =>
        {
            b.ToTable("user_blocks", Schema);
            b.HasKey(x => new { x.BlockerId, x.BlockedId });
            // Kiểm "người bán có chặn người đang xem không" khi lấy SĐT.
            b.HasIndex(x => x.BlockedId);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.BlockerId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.BlockedId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Notification>(b =>
        {
            b.ToTable("notifications", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.Property(x => x.Category).HasMaxLength(30);
            b.Property(x => x.Title).HasMaxLength(200);
            b.Property(x => x.Body).HasMaxLength(1000);
            b.Property(x => x.LinkPath).HasMaxLength(300);
            b.Property(x => x.EmailStatus).HasConversion<string>().HasMaxLength(10);
            // Chuông: thông báo mới nhất của 1 người; đếm chưa đọc dùng index một phần.
            b.HasIndex(x => new { x.UserId, x.Id }).IsDescending(false, true);
            b.HasIndex(x => x.UserId, "unread").HasFilter("read_at IS NULL").HasDatabaseName("ix_notifications_unread");
            // Job email gộp: chỉ quét thông báo đang chờ.
            b.HasIndex(x => x.UserId, "email_pending").HasFilter("email_status = 'Pending'").HasDatabaseName("ix_notifications_email_pending");
            b.HasIndex(x => x.CreatedAt);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TuXinh.Persistence.Outbox;

namespace TuXinh.Persistence;

/// <summary>
/// Mỗi module tự khai báo entity của mình qua <see cref="IModelContributor"/> và dùng schema riêng
/// (catalog, users, listings...). Persistence không tham chiếu module nào, nên thêm module mới không sửa lõi.
/// Một DbContext chung giúp giao dịch xuyên module (vd: lưu tin + ghi outbox) nằm trong một transaction.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, IEnumerable<IModelContributor> contributors)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>Khoá DataProtection (mã hoá bí mật 2FA, cookie OAuth). Lưu DB để không mất khi deploy lại container.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("postgis");
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.HasPostgresExtension("unaccent");
        // levenshtein(): tìm gần đúng theo từng từ (mục 3.3, PostgresListingSearch).
        modelBuilder.HasPostgresExtension("fuzzystrmatch");

        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new Settings.AppSettingConfiguration());
        modelBuilder.Entity<DataProtectionKey>().ToTable("data_protection_keys", "infra");

        foreach (var contributor in contributors)
        {
            contributor.Configure(modelBuilder);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Tiền VND không có phần lẻ; numeric để chính xác tuyệt đối (yêu cầu mục 10 cho thanh toán sau này).
        configurationBuilder.Properties<decimal>().HavePrecision(14, 0);
        // Chuỗi: PostgreSQL lưu text không giới hạn hiệu năng như varchar; độ dài được kiểm ở tầng API.
    }
}

/// <summary>Module đăng ký entity của mình vào model chung.</summary>
public interface IModelContributor
{
    void Configure(ModelBuilder modelBuilder);
}

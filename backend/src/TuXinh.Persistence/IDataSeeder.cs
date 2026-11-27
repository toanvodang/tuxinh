namespace TuXinh.Persistence;

/// <summary>
/// Dữ liệu khởi tạo của một module. <see cref="Order"/> nhỏ chạy trước (Catalog trước Listings).
/// Seeder phải tự kiểm tra đã có dữ liệu chưa để chạy lại nhiều lần vẫn an toàn.
/// </summary>
public interface IDataSeeder
{
    int Order { get; }

    /// <param name="includeDemoData">true chỉ ở môi trường Development: thêm người bán và tin đăng mẫu.</param>
    Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct);
}

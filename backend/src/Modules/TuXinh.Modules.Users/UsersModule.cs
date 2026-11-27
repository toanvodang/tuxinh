using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Modules;

namespace TuXinh.Modules.Users;

public sealed class UsersModule : IModule
{
    public string Name => "Users";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IModelContributor, UsersModelContributor>();
        services.AddScoped<ISellerDirectory, SellerDirectory>();
        services.AddScoped<IDataSeeder, UsersDemoSeeder>();
    }

    // Đăng ký/đăng nhập, hồ sơ, trang /shop/{username}: mốc 3.
    public void MapEndpoints(IEndpointRouteBuilder api)
    {
    }
}

internal sealed class UsersModelContributor : IModelContributor
{
    public void Configure(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<User>(b =>
        {
            b.ToTable("users", "users");
            b.HasKey(x => x.Id);
            b.Ignore(x => x.DomainEvents);
            b.Property(x => x.Email).HasMaxLength(254);
            b.Property(x => x.EmailNormalized).HasMaxLength(254);
            b.HasIndex(x => x.EmailNormalized).IsUnique();
            b.Property(x => x.DisplayName).HasMaxLength(60);
            b.Property(x => x.Username).HasMaxLength(40);
            b.HasIndex(x => x.Username).IsUnique();
            b.Property(x => x.AvatarUrl).HasMaxLength(500);
            b.Property(x => x.Bio).HasMaxLength(500);
            b.Property(x => x.Phone).HasMaxLength(20);
            b.Property(x => x.ZaloUrl).HasMaxLength(200);
            b.Property(x => x.ProvinceCode).HasMaxLength(50);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });
}

internal sealed class SellerDirectory(AppDbContext db) : ISellerDirectory
{
    public async Task<IReadOnlyDictionary<Guid, SellerSummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, SellerSummary>();
        }

        return await Project(db.Set<User>().Where(u => ids.Contains(u.Id))).ToDictionaryAsync(s => s.Id, ct);
    }

    public Task<SellerSummary?> GetByUsernameAsync(string username, CancellationToken ct) =>
        Project(db.Set<User>().Where(u => u.Username == username)).FirstOrDefaultAsync(ct);

    private static IQueryable<SellerSummary> Project(IQueryable<User> query) =>
        query.AsNoTracking()
            .Where(u => u.Status == UserStatus.Active)
            .Select(u => new SellerSummary(u.Id, u.DisplayName, u.Username, u.AvatarUrl, u.PhoneVerifiedAt != null, u.IsFoundingSeller, u.CreatedAt));
}

/// <summary>Người bán mẫu, chỉ ở Development.</summary>
internal sealed class UsersDemoSeeder(TimeProvider clock) : IDataSeeder
{
    public int Order => 20;

    public async Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        if (!includeDemoData || await db.Set<User>().AnyAsync(ct))
        {
            return;
        }

        var now = clock.GetUtcNow();
        (string Name, string Username, int DaysAgo, bool PhoneVerified, bool Founding)[] sellers =
        [
            ("Shop Thảo Vy", "shop-thao-vy", 170, true, true),
            ("Lan Pass Đồ", "lan-pass-do", 90, true, false),
            ("Minh Anh Closet", "minh-anh-closet", 45, true, false),
            ("Tủ đồ nhà Bông", "tu-do-nha-bong", 20, false, false),
            ("Hà Vintage", "ha-vintage", 3, false, false),
            ("Ngọc Secondhand", "ngoc-secondhand", 120, true, false),
        ];

        foreach (var s in sellers)
        {
            db.Add(new User($"{s.Username}@example.com", s.Name, s.Username, now.AddDays(-s.DaysAgo))
            {
                EmailVerifiedAt = now.AddDays(-s.DaysAgo),
                PhoneVerifiedAt = s.PhoneVerified ? now.AddDays(-s.DaysAgo + 1) : null,
                IsFoundingSeller = s.Founding,
            });
        }

        await db.SaveChangesAsync(ct);
    }
}

using System.Text;
using Hangfire;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using TuXinh.Modules.Users.Application;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Modules.Users.Domain;
using TuXinh.Modules.Users.Infrastructure;
using TuXinh.Persistence;
using TuXinh.Persistence.Jobs;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Modules;

namespace TuXinh.Modules.Users;

public sealed class UsersModule : IModule
{
    public string Name => "Users";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        var auth = configuration.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
        if (Encoding.UTF8.GetByteCount(auth.Jwt.SigningKey) < 32)
        {
            throw new InvalidOperationException(
                "Thiếu Auth:Jwt:SigningKey (tối thiểu 32 byte). Production đặt qua biến môi trường Auth__Jwt__SigningKey.");
        }

        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.Section));
        services.AddSingleton<IModelContributor, UsersModelContributor>();
        services.AddScoped<ISellerDirectory, SellerDirectory>();
        services.AddScoped<IPosterDirectory, PosterDirectory>();
        services.AddScoped<IUserStats, UserStats>();
        services.AddScoped<IDataSeeder, UsersDemoSeeder>();

        services.AddHttpContextAccessor();
        services.AddHttpClient("oauth", c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddSingleton<TokenService>();
        services.AddSingleton<AuthCookies>();
        services.AddScoped<SessionValidator>();
        services.AddScoped<RequestInfo>();
        services.AddScoped<UsernameGenerator>();
        services.AddScoped<ConsentService>();
        services.AddScoped<AuditLog>();
        services.AddScoped<MeQueries>();
        services.AddScoped<MeService>();
        services.AddScoped<AuthService>();
        services.AddScoped<IExternalLoginProvider, FacebookLoginProvider>();
        services.AddScoped<IExternalLoginProvider, ZaloLoginProvider>();
        services.AddScoped<AdminAccess>();
        services.AddScoped<TwoFactorService>();
        services.AddScoped<AdminUsersService>();
        services.AddScoped<IAccountNotifier, AccountNotifier>();
        services.AddScoped<UnsubscribeLinks>();
        services.AddScoped<NotificationDigestJob>();
        services.AddScoped<SocialService>();
        services.AddScoped<IUserRelations, UserRelations>();
        services.AddScoped<IUserLookup, UserLookup>();
        services.AddScoped<UnlockExpiredAccountsJob>();
        services.AddScoped<IDataSeeder, AdminBootstrapSeeder>();
        services.AddSingleton<IRecurringJobsRegistration, UsersJobs>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                // Giữ nguyên tên claim "sub"/"sid" (không đổi sang URI dài kiểu ClaimTypes.NameIdentifier).
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = auth.Jwt.Issuer,
                    ValidAudience = auth.Jwt.Audience,
                    IssuerSigningKey = TokenService.SigningKey(auth.Jwt),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AuthConstants.SubjectClaim,
                };
                o.Events = new JwtBearerEvents
                {
                    // App mobile gửi "Authorization: Bearer ..."; web gửi cookie HttpOnly.
                    OnMessageReceived = ctx =>
                    {
                        if (string.IsNullOrEmpty(ctx.Request.Headers.Authorization))
                        {
                            ctx.Token = ctx.Request.Cookies[AuthConstants.AccessCookie];
                        }

                        return Task.CompletedTask;
                    },
                    // JWT còn hạn nhưng phiên đã đăng xuất từ xa / tài khoản bị khoá → coi như chưa đăng nhập.
                    OnTokenValidated = async ctx =>
                    {
                        var userId = ctx.Principal?.UserId();
                        var sessionId = ctx.Principal?.SessionId();
                        var validator = ctx.HttpContext.RequestServices.GetRequiredService<SessionValidator>();
                        if (userId is null || sessionId is null
                            || !await validator.IsActiveAsync(sessionId.Value, userId.Value, ctx.HttpContext.RequestAborted))
                        {
                            ctx.Fail("Session revoked");
                        }
                    },
                };
            });
        // Chính sách quản trị (mục 7.1): đúng vai trò + phiên đã nhập mã 2FA. Module khác chỉ dùng tên chính sách (SharedKernel).
        services.AddScoped<IAuthorizationHandler, AdminRoleHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AdminAuthorizationResultHandler>();
        services.AddAuthorization(o =>
        {
            foreach (var (policy, roles) in AdminPolicies.Roles)
            {
                o.AddPolicy(policy, p => p.RequireAuthenticatedUser().AddRequirements(new AdminRoleRequirement(roles)));
            }
        });
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        AuthEndpoints.Map(api);
        MeEndpoints.Map(api);
        AdminUsersEndpoints.Map(api);
        SocialEndpoints.Map(api);
    }

    private sealed class UsersJobs : IRecurringJobsRegistration
    {
        public void Register(IRecurringJobManager jobs)
        {
            jobs.AddOrUpdate<UnlockExpiredAccountsJob>("users-unlock-expired", j => j.RunAsync(CancellationToken.None), "*/10 * * * *");
            // Email gộp thông báo (mục 6.5): 1 lần/ngày lúc 19:00 giờ Việt Nam (12:00 UTC).
            jobs.AddOrUpdate<NotificationDigestJob>("users-notification-digest", j => j.RunAsync(CancellationToken.None), "0 12 * * *");
        }
    }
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

    public Task<SellerContact?> GetContactAsync(Guid sellerId, CancellationToken ct) =>
        db.Set<User>().AsNoTracking()
            .Where(u => u.Id == sellerId && u.Status == UserStatus.Active)
            .Select(u => new SellerContact(u.ShowPhone ? u.Phone : null, u.ZaloUrl))
            .FirstOrDefaultAsync(ct);

    private static IQueryable<SellerSummary> Project(IQueryable<User> query) =>
        query.AsNoTracking()
            .Where(u => u.Status == UserStatus.Active)
            .Select(u => new SellerSummary(
                u.Id, u.DisplayName, u.Username, u.AvatarUrl, u.PhoneVerifiedAt != null, u.IsFoundingSeller, u.CreatedAt, u.Bio, u.ProvinceCode));
}

internal sealed class PosterDirectory(AppDbContext db, ConsentService consents) : IPosterDirectory
{
    public async Task<PosterStatus?> GetAsync(Guid userId, CancellationToken ct)
    {
        var u = await db.Set<User>().AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => new { x.Status, Email = x.EmailVerifiedAt != null, Phone = x.PhoneVerifiedAt != null, Staff = x.AdminRole != null })
            .FirstOrDefaultAsync(ct);
        return u is null
            ? null
            : new PosterStatus(u.Status == UserStatus.Active, u.Email, u.Phone, (await consents.PendingAsync(userId, ct)).Count > 0, u.Staff);
    }
}

/// <summary>Số tài khoản mới theo kỳ cho dashboard quản trị (mục 7.5).</summary>
internal sealed class UserStats(AppDbContext db) : IUserStats
{
    public async Task<IReadOnlyDictionary<DateOnly, int>> NewUsersAsync(string unit, DateOnly from, DateOnly toExclusive, CancellationToken ct)
    {
        var rows = await db.Database.SqlQueryRaw<PeriodCount>(
            """
            SELECT date_trunc(@unit, created_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date AS period, count(*)::int AS count
            FROM users.users
            WHERE created_at >= (@from::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh')
              AND created_at < (@to::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh')
            GROUP BY 1
            """,
            new Npgsql.NpgsqlParameter("unit", unit),
            new Npgsql.NpgsqlParameter("from", from),
            new Npgsql.NpgsqlParameter("to", toExclusive))
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Period, r => r.Count);
    }

    private sealed class PeriodCount
    {
        public DateOnly Period { get; set; }
        public int Count { get; set; }
    }
}

/// <summary>Người bán mẫu, chỉ ở Development. Mật khẩu chung <see cref="DemoPassword"/> để thử đăng nhập.</summary>
internal sealed class UsersDemoSeeder(TimeProvider clock, IPasswordHasher<User> hasher, ConsentService consents) : IDataSeeder
{
    public const string DemoPassword = "tuxinh123";

    public int Order => 20;

    public async Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        if (!includeDemoData)
        {
            return;
        }

        if (await db.Set<User>().AnyAsync(ct))
        {
            // DB dev tạo trước khi có SĐT mẫu / mật khẩu: điền bù để thử mà không phải xoá DB.
            await db.Set<User>()
                .Where(u => u.Phone == null && u.Email != null && u.Email.EndsWith("@example.com"))
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Phone, "0900000000"), ct);
            var noPassword = await db.Set<User>()
                .Where(u => u.PasswordHash == null && u.Email != null && u.Email.EndsWith("@example.com"))
                .ToListAsync(ct);
            noPassword.ForEach(u => u.PasswordHash = hasher.HashPassword(u, DemoPassword));
            await db.SaveChangesAsync(ct);
            await AddDemoConsentsAsync(db, ct);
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

        for (var i = 0; i < sellers.Length; i++)
        {
            var s = sellers[i];
            var user = new User($"{s.Username}@example.com", s.Name, s.Username, now.AddDays(-s.DaysAgo))
            {
                EmailVerifiedAt = now.AddDays(-s.DaysAgo),
                // Số giả 0900 000 00x (không phải thuê bao thật). Người bán cuối chọn ẩn số để thử nhánh "ẩn SĐT".
                Phone = $"090000000{i + 1}",
                ShowPhone = i < sellers.Length - 1,
                PhoneVerifiedAt = s.PhoneVerified ? now.AddDays(-s.DaysAgo + 1) : null,
                IsFoundingSeller = s.Founding,
                Bio = i == 0 ? "Pass lại đồ đi tiệc, váy công sở mặc 1–2 lần. Hàng đúng mô tả, xem tận nơi ở Hà Nội." : null,
                ProvinceCode = i == 0 ? "ha-noi" : null,
            };
            user.PasswordHash = hasher.HashPassword(user, DemoPassword);
            db.Add(user);
        }

        await db.SaveChangesAsync(ct);
        await AddDemoConsentsAsync(db, ct);
    }

    /// <summary>Người bán mẫu coi như đã đồng ý điều khoản phiên bản hiện hành (để thử đăng tin ngay).</summary>
    private async Task AddDemoConsentsAsync(AppDbContext db, CancellationToken ct)
    {
        var demoIds = await db.Set<User>().Where(u => u.Email != null && u.Email.EndsWith("@example.com")).Select(u => u.Id).ToListAsync(ct);
        var versions = await consents.CurrentVersionsAsync(ct);
        var now = clock.GetUtcNow();
        foreach (var id in demoIds)
        {
            foreach (var pending in await consents.PendingAsync(id, ct))
            {
                db.Add(new UserConsent(id, pending.Document, versions[pending.Document], now, null, "demo-seed"));
            }
        }

        await db.SaveChangesAsync(ct);
    }
}

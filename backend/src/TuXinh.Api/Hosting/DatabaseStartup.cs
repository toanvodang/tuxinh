using Hangfire;
using Microsoft.EntityFrameworkCore;
using TuXinh.Persistence;
using TuXinh.Persistence.Jobs;

namespace TuXinh.Api.Hosting;

internal static class DatabaseStartup
{
    /// <summary>
    /// Database:MigrateOnStartup = true (dev, staging 1 máy): tự chạy migration + seed lúc khởi động.
    /// Production nhiều máy: tắt cờ, chạy migration bằng bundle trong bước deploy (xem README).
    /// Dữ liệu mẫu (người bán, tin đăng) chỉ thêm khi Database:SeedDemoData = true (dev, staging). Production: false.
    /// </summary>
    public static async Task PrepareDatabaseAsync(this WebApplication app)
    {
        if (!app.Configuration.GetValue("Database:MigrateOnStartup", false))
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        var includeDemo = app.Configuration.GetValue("Database:SeedDemoData", false);
        if (includeDemo && app.Environment.IsProduction())
        {
            throw new InvalidOperationException("Database:SeedDemoData không được bật ở Production.");
        }
        foreach (var seeder in scope.ServiceProvider.GetServices<IDataSeeder>().OrderBy(s => s.Order))
        {
            await seeder.SeedAsync(db, includeDemo, CancellationToken.None);
        }
    }

    public static void RegisterRecurringJobs(this WebApplication app)
    {
        var jobs = app.Services.GetRequiredService<IRecurringJobManager>();
        foreach (var registration in app.Services.GetServices<IRecurringJobsRegistration>())
        {
            registration.Register(jobs);
        }
    }
}

using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuXinh.Persistence.Email;
using TuXinh.Persistence.Jobs;
using TuXinh.Persistence.Outbox;
using TuXinh.Persistence.Settings;
using TuXinh.Persistence.Storage;
using TuXinh.SharedKernel.Email;
using TuXinh.SharedKernel.Storage;

namespace TuXinh.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public const string ConnectionStringName = "Main";

    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Missing ConnectionStrings:{ConnectionStringName}");

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<DomainEventsToOutboxInterceptor>();

        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            options.UseNpgsql(connectionString, npgsql =>
            {
                npgsql.UseNetTopologySuite();
                npgsql.MigrationsHistoryTable("__ef_migrations", "infra");
                // Không bật EnableRetryOnFailure: nó cấm transaction tự mở (outbox, job) trừ khi bọc execution strategy.
            });
            options.UseSnakeCaseNamingConvention();
            options.AddInterceptors(sp.GetRequiredService<DomainEventsToOutboxInterceptor>());
        });

        // Hangfire lưu job ngay trong PostgreSQL (schema "hangfire"): không cần thêm Redis/server riêng.
        services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(connectionString), new PostgreSqlStorageOptions
            {
                SchemaName = "hangfire",
                PrepareSchemaIfNecessary = true,
            }));

        services.AddDataProtection()
            .SetApplicationName("tuxinh")
            .PersistKeysToDbContext<AppDbContext>();

        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.Section));
        services.AddScoped<IEmailQueue, HangfireEmailQueue>();
        services.AddScoped<SendEmailJob>();

        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.Section));
        services.AddSingleton<S3FileStorage>();
        services.AddSingleton<IFileStorage>(sp => sp.GetRequiredService<S3FileStorage>());
        services.AddSingleton<IImageProcessor, VipsImageProcessor>();
        services.AddHostedService<StorageBucketInitializer>();

        services.AddScoped<OutboxDispatcher>();
        services.AddScoped<IAppSettings, AppSettings>();
        services.AddScoped<IDataSeeder, PlatformSeeder>();
        services.AddSingleton<IRecurringJobsRegistration, OutboxJobs>();
        return services;
    }

    private sealed class OutboxJobs : IRecurringJobsRegistration
    {
        public void Register(IRecurringJobManager jobs) =>
            jobs.AddOrUpdate<OutboxDispatcher>("outbox-dispatch", d => d.DispatchPendingAsync(CancellationToken.None), Cron.Minutely);
    }
}

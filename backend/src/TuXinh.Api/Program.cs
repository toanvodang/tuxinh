using Hangfire;
using Serilog;
using TuXinh.Api.Hosting;
using TuXinh.Modules.Catalog;
using TuXinh.Modules.Listings;
using TuXinh.Modules.Users;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Modules;
using TuXinh.SharedKernel.Storage;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Danh sách module. Giai đoạn sau thêm Promotion / Orders / Payments / Chat vào đây.
    IModule[] modules = [new CatalogModule(), new UsersModule(), new ListingsModule()];

    builder.AddObservability();
    builder.WebHost.ConfigureKestrel(k =>
    {
        k.AddServerHeader = false;
        k.Limits.MaxRequestBodySize = 1 * 1024 * 1024; // 1 MB cho JSON; endpoint tải ảnh sẽ nới riêng.
    });

    builder.Services.AddPersistence(builder.Configuration);
    builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.Section));
    builder.Services.AddMemoryCache();
    builder.Services.AddHybridCache(); // Nhiều server: thêm AddStackExchangeRedisCache(...), HybridCache tự dùng làm tầng 2.
    builder.Services.AddProblemDetails();
    builder.Services.AddOpenApi("v1");
    builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);
    builder.Services.AddHangfireServer(o => o.WorkerCount = Math.Max(2, Environment.ProcessorCount));
    builder.AddApiSecurity();

    foreach (var module in modules)
    {
        module.AddServices(builder.Services, builder.Configuration);
    }

    var app = builder.Build();

    app.UseApiSecurity();
    app.UseSerilogRequestLogging(o =>
        o.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0} ms");

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        Scalar.AspNetCore.ScalarEndpointRouteBuilderExtensions.MapScalarApiReference(app);
        // Bảng theo dõi Hangfire chỉ mở khi dev. Production: gắn sau đăng nhập quản trị (mốc 5).
        app.UseHangfireDashboard("/jobs");
    }

    app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
    app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") });

    var api = app.MapGroup("/api/v1");
    foreach (var module in modules)
    {
        module.MapEndpoints(api);
    }

    await app.PrepareDatabaseAsync();
    app.RegisterRecurringJobs();

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "API stopped unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Cho test tích hợp (WebApplicationFactory) tham chiếu.</summary>
public partial class Program;

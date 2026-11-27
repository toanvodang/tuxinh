using Serilog;
using Serilog.Events;

namespace TuXinh.Api.Hosting;

internal static class ObservabilityExtensions
{
    /// <summary>
    /// Serilog: log có cấu trúc ra console (Docker gom lại) + file xoay vòng theo ngày.
    /// Sentry: chỉ bật khi có Sentry:Dsn; không gửi dữ liệu cá nhân (IP, cookie, body).
    /// Không bao giờ log mật khẩu, token, số điện thoại, nội dung request body.
    /// </summary>
    public static void AddObservability(this WebApplicationBuilder builder)
    {
        builder.Services.AddSerilog((services, config) => config
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .MinimumLevel.Override("Hangfire", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("App", "tuxinh-api")
            .WriteTo.Console()
            .WriteTo.File(
                Path.Combine(builder.Configuration["Logging:FilePath"] ?? "logs", "api-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                fileSizeLimitBytes: 100 * 1024 * 1024,
                rollOnFileSizeLimit: true)
            .WriteTo.Sentry(o =>
            {
                o.MinimumEventLevel = LogEventLevel.Error;
                o.MinimumBreadcrumbLevel = LogEventLevel.Information;
            }));

        var dsn = builder.Configuration["Sentry:Dsn"];
        if (!string.IsNullOrWhiteSpace(dsn))
        {
            builder.WebHost.UseSentry(o =>
            {
                o.Dsn = dsn;
                o.SendDefaultPii = false;
                o.Environment = builder.Environment.EnvironmentName;
                o.TracesSampleRate = 0.05;
            });
        }
    }
}

using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuXinh.Modules.Listings.Application;
using TuXinh.Modules.Listings.Contracts;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Listings.Infrastructure;
using TuXinh.Persistence;
using TuXinh.Persistence.Jobs;
using TuXinh.SharedKernel.Http;
using TuXinh.SharedKernel.Modules;

namespace TuXinh.Modules.Listings;

public sealed class ListingsModule : IModule
{
    public string Name => "Listings";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IModelContributor, ListingsModelContributor>();
        services.AddScoped<IListingSearch, PostgresListingSearch>();
        services.AddScoped<IPromotedListingsProvider, NoPromotedListings>();
        services.AddScoped<ListingCardFactory>();
        services.AddScoped<ListingQueryParser>();
        services.AddScoped<ListingQueries>();
        services.AddScoped<ExpireListingsJob>();
        services.AddSingleton<IRecurringJobsRegistration, ListingsJobs>();
        services.AddScoped<IDataSeeder, ListingsDemoSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGet("/home", async (ListingQueries queries, CancellationToken ct) =>
                TypedResults.Ok(await queries.GetHomeAsync(ct)))
            .WithTags("Listings")
            .WithName("GetHome")
            .WithPublicCache(30); // Trang chủ cache 30–60 giây (mục 5.1).

        var listings = api.MapGroup("/listings").WithTags("Listings");

        listings.MapGet("/", async Task<IResult> (HttpRequest request, ListingQueryParser parser, IListingSearch search, CancellationToken ct) =>
            {
                var (query, errors, _) = await parser.ParseAsync(request.Query, ct);
                if (query is null)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                return TypedResults.Ok(await search.SearchAsync(query, ct));
            })
            .WithName("SearchListings")
            .WithSummary("Danh sách tin có lọc, sắp xếp, phân trang keyset.")
            .WithPublicCache(30);

        listings.MapGet("/{seq:long}", async Task<IResult> (long seq, ListingQueries queries, CancellationToken ct) =>
                await queries.GetDetailAsync(seq, ct) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound())
            .WithName("GetListing")
            .WithPublicCache(60);

        listings.MapPost("/{seq:long}/views", async (long seq, HttpContext http, ListingQueries queries, CancellationToken ct) =>
            {
                await queries.RecordViewAsync(seq, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(), ct);
                return TypedResults.NoContent();
            })
            .WithName("RecordListingView")
            .RequireRateLimiting(RateLimitPolicies.Events);
    }

    private sealed class ListingsJobs : IRecurringJobsRegistration
    {
        public void Register(IRecurringJobManager jobs) =>
            jobs.AddOrUpdate<ExpireListingsJob>("listings-expire", j => j.RunAsync(CancellationToken.None), "*/15 * * * *");
    }
}

/// <summary>Tin quá hạn (mặc định 30 ngày) tự chuyển "Hết hạn" (mục 4.4). Nhắc email trước 3 ngày: mốc 6.</summary>
internal sealed class ExpireListingsJob(AppDbContext db, TimeProvider clock)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Set<Listing>()
            .Where(l => l.Status == ListingStatus.Active && l.ExpiresAt < now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Status, ListingStatus.Expired)
                .SetProperty(l => l.UpdatedAt, now), ct);
    }
}

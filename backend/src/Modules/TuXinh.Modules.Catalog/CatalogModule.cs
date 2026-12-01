using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuXinh.Modules.Catalog.Contracts;
using TuXinh.Modules.Catalog.Infrastructure;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Http;
using TuXinh.SharedKernel.Modules;

namespace TuXinh.Modules.Catalog;

public sealed class CatalogModule : IModule
{
    public string Name => "Catalog";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IModelContributor, CatalogModelContributor>();
        services.AddScoped<ICatalogReader, CatalogReader>();
        services.AddScoped<IDataSeeder, CatalogSeeder>();
        services.AddScoped<CatalogAdmin>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var categories = api.MapGroup("/categories").WithTags("Catalog");

        categories.MapGet("/", async (ICatalogReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetCategoryTreeAsync(ct)))
            .WithName("GetCategoryTree")
            .WithPublicCache(300);

        categories.MapGet("/{slug}", async Task<IResult> (string slug, ICatalogReader reader, CancellationToken ct) =>
                await reader.GetCategoryAsync(slug, ct) is { } detail ? TypedResults.Ok(detail) : TypedResults.NotFound())
            .WithName("GetCategory")
            .WithPublicCache(300);

        var locations = api.MapGroup("/locations").WithTags("Catalog");

        locations.MapGet("/provinces", async (ICatalogReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetProvincesAsync(ct)))
            .WithName("GetProvinces")
            .WithPublicCache(3600);

        locations.MapGet("/provinces/{code}/wards", async (string code, ICatalogReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetWardsAsync(code, ct)))
            .WithName("GetWards")
            .WithPublicCache(3600);

        CatalogAdminEndpoints.Map(api);
    }
}

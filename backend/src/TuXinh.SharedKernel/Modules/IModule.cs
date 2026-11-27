using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TuXinh.SharedKernel.Modules;

/// <summary>
/// Một module nghiệp vụ (Catalog, Listings, Users, sau này Orders/Payments/Promotion...).
/// Thêm module mới = thêm 1 project cài interface này và khai báo trong Program.cs; không sửa module khác.
/// </summary>
public interface IModule
{
    string Name { get; }

    void AddServices(IServiceCollection services, IConfiguration configuration);

    /// <param name="api">Nhóm route đã có tiền tố <c>/api/v1</c>.</param>
    void MapEndpoints(IEndpointRouteBuilder api);
}

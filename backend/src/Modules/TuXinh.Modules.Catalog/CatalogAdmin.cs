using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using TuXinh.Modules.Catalog.Domain;
using TuXinh.Modules.Catalog.Infrastructure;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Admin;
using TuXinh.SharedKernel.Auth;
using TuXinh.SharedKernel.Text;

namespace TuXinh.Modules.Catalog;

public sealed record AdminCategoryAttributeDto(Guid AttributeId, string Code, string Name, bool IsRequired, bool IsFilterable, int SortOrder);

public sealed record AdminCategoryDto(
    Guid Id, Guid? ParentId, string Name, string Slug, short Level, int SortOrder, bool IsActive, bool IsFeatured,
    IReadOnlyList<AdminCategoryAttributeDto> Attributes);

public sealed record AdminAttributeDto(
    Guid Id, string Code, string Name, string DataType, string? Unit, string? Group, bool AllowCustomValue, int SortOrder,
    IReadOnlyList<AttributeOption> Options);

public sealed record CreateCategoryRequest(Guid? ParentId, string Name, string? Slug, int SortOrder, bool IsFeatured);

public sealed record UpdateCategoryRequest(string Name, int SortOrder, bool IsActive, bool IsFeatured);

public sealed record CategoryAttributeInput(Guid AttributeId, bool IsRequired, bool IsFilterable, int SortOrder);

public sealed record SetCategoryAttributesRequest(IReadOnlyList<CategoryAttributeInput> Items);

public sealed record SaveAttributeRequest(
    string? Code, string Name, string? DataType, string? Unit, string? Group, bool AllowCustomValue, int SortOrder,
    IReadOnlyList<AttributeOption>? Options);

public sealed record AdminProvinceDto(string Code, string Name, string? ShortName, string Slug, int Wards);

public sealed record AdminWardDto(string Code, string Name, string Slug, double Latitude, double Longitude, bool ManualOverride);

public sealed record UpdateProvinceRequest(string Name, string? ShortName);

public sealed record UpdateWardRequest(string Name, double Latitude, double Longitude);

/// <summary>
/// Quản lý danh mục, thuộc tính theo danh mục, đơn vị hành chính (mục 7.2). Chỉ quản trị viên sửa (đụng tới mọi tin đăng);
/// mọi vai trò quản trị xem được. Sửa xong xoá cache danh mục — web cập nhật sau tối đa 5 phút (ISR).
/// Không xoá danh mục / thuộc tính: tin cũ đang trỏ tới — chỉ tắt (ẩn) danh mục.
/// </summary>
internal sealed partial class CatalogAdmin(AppDbContext db, HybridCache cache, IAdminAuditLog audit)
{
    public async Task<IReadOnlyList<AdminCategoryDto>> GetCategoriesAsync(CancellationToken ct)
    {
        var categories = await db.Set<Category>().AsNoTracking().OrderBy(c => c.Level).ThenBy(c => c.SortOrder).ToListAsync(ct);
        var links = await db.Set<CategoryAttribute>().AsNoTracking()
            .Join(db.Set<AttributeDefinition>(), l => l.AttributeId, a => a.Id, (l, a) => new { l, a.Code, a.Name })
            .ToListAsync(ct);
        return categories.Select(c => new AdminCategoryDto(c.Id, c.ParentId, c.Name, c.Slug, c.Level, c.SortOrder, c.IsActive, c.IsFeatured,
            links.Where(x => x.l.CategoryId == c.Id).OrderBy(x => x.l.SortOrder)
                .Select(x => new AdminCategoryAttributeDto(x.l.AttributeId, x.Code, x.Name, x.l.IsRequired, x.l.IsFilterable, x.l.SortOrder))
                .ToList())).ToList();
    }

    public async Task<IResult> CreateCategoryAsync(CreateCategoryRequest body, CancellationToken ct)
    {
        var name = body.Name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 100)
        {
            return Invalid("name", "Tên danh mục từ 2 đến 100 ký tự.");
        }

        Category? parent = null;
        if (body.ParentId is { } parentId && (parent = await db.Set<Category>().FirstOrDefaultAsync(c => c.Id == parentId, ct)) is null)
        {
            return Invalid("parentId", "Danh mục cha không tồn tại.");
        }

        if (parent is { Level: >= Category.MaxLevel })
        {
            return Invalid("parentId", $"Danh mục tối đa {Category.MaxLevel} cấp.");
        }

        var slug = VietnameseText.Slugify(string.IsNullOrWhiteSpace(body.Slug) ? name : body.Slug, 100);
        if (slug.Length < 2)
        {
            return Invalid("slug", "Đường dẫn không hợp lệ.");
        }

        if (await db.Set<Category>().AnyAsync(c => c.Slug == slug, ct))
        {
            return Invalid("slug", $"Đường dẫn “{slug}” đã có danh mục khác dùng.");
        }

        var category = new Category(name, slug, parent, body.SortOrder) { IsFeatured = body.IsFeatured };
        db.Add(category);
        audit.Record("category.create", "category", category.Id.ToString(), null, new { name, slug, body.ParentId });
        await db.SaveChangesAsync(ct);
        await InvalidateAsync(ct);
        return TypedResults.Ok(new { category.Id, category.Slug });
    }

    public async Task<IResult> UpdateCategoryAsync(Guid id, UpdateCategoryRequest body, CancellationToken ct)
    {
        var name = body.Name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 100)
        {
            return Invalid("name", "Tên danh mục từ 2 đến 100 ký tự.");
        }

        var category = await db.Set<Category>().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (category is null)
        {
            return TypedResults.NotFound();
        }

        var before = new { category.Name, category.SortOrder, category.IsActive, category.IsFeatured };
        category.Edit(name, body.SortOrder, body.IsActive, body.IsFeatured);
        audit.Record("category.update", "category", id.ToString(), before, new { name, body.SortOrder, body.IsActive, body.IsFeatured });
        await db.SaveChangesAsync(ct);
        await InvalidateAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Gán bộ thuộc tính cho danh mục (thay thế toàn bộ). Danh mục con kế thừa thuộc tính của cha.</summary>
    public async Task<IResult> SetCategoryAttributesAsync(Guid id, SetCategoryAttributesRequest body, CancellationToken ct)
    {
        if (!await db.Set<Category>().AnyAsync(c => c.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var items = (body.Items ?? []).DistinctBy(i => i.AttributeId).ToList();
        var ids = items.Select(i => i.AttributeId).ToList();
        if (await db.Set<AttributeDefinition>().CountAsync(a => ids.Contains(a.Id), ct) != ids.Count)
        {
            return Invalid("items", "Có thuộc tính không tồn tại.");
        }

        var current = await db.Set<CategoryAttribute>().Where(l => l.CategoryId == id).ToListAsync(ct);
        audit.Record("category.attributes", "category", id.ToString(),
            current.Select(l => new { l.AttributeId, l.IsRequired, l.IsFilterable, l.SortOrder }),
            items);
        // Xoá rồi thêm lại cùng khoá (danh mục, thuộc tính): 2 lần SaveChanges trong một transaction.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.RemoveRange(current);
        await db.SaveChangesAsync(ct);
        db.AddRange(items.Select(i => new CategoryAttribute(id, i.AttributeId, i.IsRequired, i.IsFilterable, i.SortOrder)));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await InvalidateAsync(ct);
        return TypedResults.NoContent();
    }

    public async Task<IReadOnlyList<AdminAttributeDto>> GetAttributesAsync(CancellationToken ct) =>
        (await db.Set<AttributeDefinition>().AsNoTracking().OrderBy(a => a.SortOrder).ToListAsync(ct))
        .Select(a => new AdminAttributeDto(a.Id, a.Code, a.Name, a.DataType.ToString(), a.Unit, a.Group, a.AllowCustomValue, a.SortOrder, a.Options))
        .ToList();

    public async Task<IResult> CreateAttributeAsync(SaveAttributeRequest body, CancellationToken ct)
    {
        var code = body.Code?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!AttributeCode().IsMatch(code))
        {
            return Invalid("code", "Mã thuộc tính: 2–50 ký tự a-z, 0-9, dấu gạch dưới (vd: sleeve_length). Không đổi được sau khi tạo.");
        }

        if (!Enum.TryParse<AttributeDataType>(body.DataType, out var type))
        {
            return Invalid("dataType", "Chọn kiểu dữ liệu.");
        }

        if (await db.Set<AttributeDefinition>().AnyAsync(a => a.Code == code, ct))
        {
            return Invalid("code", $"Đã có thuộc tính mã “{code}”.");
        }

        if (Check(body, type, out var options) is { } error)
        {
            return error;
        }

        var attribute = new AttributeDefinition(code, body.Name.Trim(), type, body.SortOrder, Clean(body.Unit, 20), Clean(body.Group, 50), body.AllowCustomValue);
        attribute.Edit(attribute.Name, attribute.Unit, attribute.Group, attribute.AllowCustomValue, attribute.SortOrder, options);
        db.Add(attribute);
        audit.Record("attribute.create", "attribute", attribute.Id.ToString(), null, new { code, body.Name, body.DataType, options });
        await db.SaveChangesAsync(ct);
        await InvalidateAsync(ct);
        return TypedResults.Ok(new { attribute.Id });
    }

    public async Task<IResult> UpdateAttributeAsync(Guid id, SaveAttributeRequest body, CancellationToken ct)
    {
        var attribute = await db.Set<AttributeDefinition>().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (attribute is null)
        {
            return TypedResults.NotFound();
        }

        if (Check(body, attribute.DataType, out var options) is { } error)
        {
            return error;
        }

        var before = new { attribute.Name, attribute.Unit, attribute.Group, attribute.AllowCustomValue, attribute.SortOrder, attribute.Options };
        attribute.Edit(body.Name.Trim(), Clean(body.Unit, 20), Clean(body.Group, 50), body.AllowCustomValue, body.SortOrder, options);
        audit.Record("attribute.update", "attribute", id.ToString(), before,
            new { attribute.Name, attribute.Unit, attribute.Group, attribute.AllowCustomValue, attribute.SortOrder, attribute.Options });
        await db.SaveChangesAsync(ct);
        await InvalidateAsync(ct);
        return TypedResults.NoContent();
    }

    public async Task<IReadOnlyList<AdminProvinceDto>> GetProvincesAsync(CancellationToken ct) =>
        await db.Set<Province>().AsNoTracking().OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new AdminProvinceDto(p.Code, p.Name, p.ShortName, p.Slug, db.Set<Ward>().Count(w => w.ProvinceCode == p.Code)))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<AdminWardDto>> GetWardsAsync(string provinceCode, CancellationToken ct) =>
        (await db.Set<Ward>().AsNoTracking().Where(w => w.ProvinceCode == provinceCode).OrderBy(w => w.Name).ToListAsync(ct))
        .Select(w => new AdminWardDto(w.Code, w.Name, w.Slug, w.Center.Y, w.Center.X, w.ManualOverride))
        .ToList();

    public async Task<IResult> UpdateProvinceAsync(string code, UpdateProvinceRequest body, CancellationToken ct)
    {
        var name = body.Name?.Trim() ?? string.Empty;
        var shortName = Clean(body.ShortName, 50);
        if (name.Length is < 2 or > 100)
        {
            return Invalid("name", "Tên từ 2 đến 100 ký tự.");
        }

        var province = await db.Set<Province>().FirstOrDefaultAsync(p => p.Code == code, ct);
        if (province is null)
        {
            return TypedResults.NotFound();
        }

        audit.Record("province.update", "province", code, new { province.Name, province.ShortName }, new { name, shortName });
        province.Rename(name, shortName);
        await db.SaveChangesAsync(ct);
        await InvalidateAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Sửa tên / toạ độ tâm phường (vd. file chính thức sai). Đánh dấu sửa tay để đồng bộ file sau này không ghi đè.</summary>
    public async Task<IResult> UpdateWardAsync(string code, UpdateWardRequest body, CancellationToken ct)
    {
        var name = body.Name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 100)
        {
            return Invalid("name", "Tên từ 2 đến 100 ký tự.");
        }

        // Khung toạ độ Việt Nam (kể cả biển đảo): chặn gõ nhầm kinh/vĩ độ.
        if (body.Latitude is < 7 or > 24 || body.Longitude is < 101 or > 118)
        {
            return Invalid("latitude", "Toạ độ nằm ngoài Việt Nam (vĩ độ 7–24, kinh độ 101–118).");
        }

        var ward = await db.Set<Ward>().FirstOrDefaultAsync(w => w.Code == code, ct);
        if (ward is null)
        {
            return TypedResults.NotFound();
        }

        audit.Record("ward.update", "ward", code, new { ward.Name, lat = ward.Center.Y, lng = ward.Center.X }, new { name, lat = body.Latitude, lng = body.Longitude });
        ward.EditByAdmin(name, body.Latitude, body.Longitude);
        await db.SaveChangesAsync(ct);
        await InvalidateAsync(ct);
        return TypedResults.NoContent();
    }

    private static IResult? Check(SaveAttributeRequest body, AttributeDataType type, out List<AttributeOption> options)
    {
        options = [];
        var name = body.Name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 100)
        {
            return Invalid("name", "Tên thuộc tính từ 2 đến 100 ký tự.");
        }

        if (type is AttributeDataType.SingleSelect or AttributeDataType.MultiSelect)
        {
            foreach (var o in body.Options ?? [])
            {
                var value = o.Value?.Trim().ToLowerInvariant() ?? string.Empty;
                var label = o.Label?.Trim() ?? string.Empty;
                if (!OptionValue().IsMatch(value) || label.Length is 0 or > 60)
                {
                    return Invalid("options", $"Lựa chọn “{label}”: giá trị 1–60 ký tự a-z, 0-9, gạch ngang/dưới; nhãn 1–60 ký tự.");
                }

                if (options.Any(x => x.Value == value))
                {
                    return Invalid("options", $"Giá trị “{value}” bị trùng.");
                }

                options.Add(new AttributeOption(value, label));
            }

            if (options.Count == 0 && !body.AllowCustomValue)
            {
                return Invalid("options", "Thêm ít nhất một lựa chọn.");
            }

            if (options.Count > 300)
            {
                return Invalid("options", "Tối đa 300 lựa chọn.");
            }
        }

        return null;
    }

    private async Task InvalidateAsync(CancellationToken ct) => await cache.RemoveByTagAsync(CatalogReader.CacheTag, ct);

    private static string? Clean(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim() is var v && v.Length > max ? v[..max] : value.Trim();

    private static IResult Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    [GeneratedRegex("^[a-z][a-z0-9_]{1,49}$")]
    private static partial Regex AttributeCode();

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,59}$")]
    private static partial Regex OptionValue();
}

internal static class CatalogAdminEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var read = api.MapGroup("/admin/catalog").WithTags("Admin: catalog").RequireAuthorization(AdminPolicies.Any).AddEndpointFilter(NoStore);
        var write = api.MapGroup("/admin/catalog").WithTags("Admin: catalog").RequireAuthorization(AdminPolicies.System).AddEndpointFilter(NoStore);

        read.MapGet("/categories", async (CatalogAdmin s, CancellationToken ct) => TypedResults.Ok(await s.GetCategoriesAsync(ct)))
            .WithName("AdminGetCategories");
        write.MapPost("/categories", (CreateCategoryRequest body, CatalogAdmin s, CancellationToken ct) => s.CreateCategoryAsync(body, ct))
            .WithName("AdminCreateCategory");
        write.MapPut("/categories/{id:guid}", (Guid id, UpdateCategoryRequest body, CatalogAdmin s, CancellationToken ct) => s.UpdateCategoryAsync(id, body, ct))
            .WithName("AdminUpdateCategory");
        write.MapPut("/categories/{id:guid}/attributes", (Guid id, SetCategoryAttributesRequest body, CatalogAdmin s, CancellationToken ct) =>
                s.SetCategoryAttributesAsync(id, body, ct))
            .WithName("AdminSetCategoryAttributes");

        read.MapGet("/attributes", async (CatalogAdmin s, CancellationToken ct) => TypedResults.Ok(await s.GetAttributesAsync(ct)))
            .WithName("AdminGetAttributes");
        write.MapPost("/attributes", (SaveAttributeRequest body, CatalogAdmin s, CancellationToken ct) => s.CreateAttributeAsync(body, ct))
            .WithName("AdminCreateAttribute");
        write.MapPut("/attributes/{id:guid}", (Guid id, SaveAttributeRequest body, CatalogAdmin s, CancellationToken ct) => s.UpdateAttributeAsync(id, body, ct))
            .WithName("AdminUpdateAttribute");

        read.MapGet("/provinces", async (CatalogAdmin s, CancellationToken ct) => TypedResults.Ok(await s.GetProvincesAsync(ct)))
            .WithName("AdminGetProvinces");
        read.MapGet("/provinces/{code}/wards", async (string code, CatalogAdmin s, CancellationToken ct) => TypedResults.Ok(await s.GetWardsAsync(code, ct)))
            .WithName("AdminGetWards");
        write.MapPut("/provinces/{code}", (string code, UpdateProvinceRequest body, CatalogAdmin s, CancellationToken ct) => s.UpdateProvinceAsync(code, body, ct))
            .WithName("AdminUpdateProvince");
        write.MapPut("/wards/{code}", (string code, UpdateWardRequest body, CatalogAdmin s, CancellationToken ct) => s.UpdateWardAsync(code, body, ct))
            .WithName("AdminUpdateWard");
    }

    private static async ValueTask<object?> NoStore(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        ctx.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(ctx);
    }
}

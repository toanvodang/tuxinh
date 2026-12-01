using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.SharedKernel.Admin;
using TuXinh.SharedKernel.Auth;

namespace TuXinh.Modules.Admin;

/// <summary>
/// Một dòng nhật ký thao tác quản trị (mục 7.4). Bảng chỉ thêm: trigger trong DB chặn UPDATE / DELETE / TRUNCATE,
/// kể cả khi có lỗi trong code hay ai đó chạy câu lệnh tay bằng tài khoản ứng dụng.
/// </summary>
public sealed class AdminAuditEntry
{
    public long Id { get; private set; }
    public Guid ActorId { get; init; }
    public required string Action { get; init; }
    public required string TargetType { get; init; }
    public string? TargetId { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }
    public string? Reason { get; init; }
    public DateTimeOffset At { get; init; }
    public string? Ip { get; init; }
    public string? UserAgent { get; init; }
}

internal sealed class AdminModelContributor : IModelContributor
{
    public const string Schema = "admin";

    public void Configure(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AdminAuditEntry>(b =>
        {
            b.ToTable("audit_log", Schema);
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).UseIdentityAlwaysColumn();
            b.Property(x => x.Action).HasMaxLength(50);
            b.Property(x => x.TargetType).HasMaxLength(30);
            b.Property(x => x.TargetId).HasMaxLength(100);
            b.Property(x => x.Before).HasColumnType("jsonb");
            b.Property(x => x.After).HasColumnType("jsonb");
            b.Property(x => x.Reason).HasMaxLength(500);
            b.Property(x => x.Ip).HasMaxLength(45);
            b.Property(x => x.UserAgent).HasMaxLength(300);
            b.HasIndex(x => x.At);
            b.HasIndex(x => new { x.ActorId, x.Id });
            b.HasIndex(x => new { x.TargetType, x.TargetId, x.Id });
        });
}

/// <summary>Ghi nhật ký vào DbContext của request; lưu cùng SaveChanges của thao tác (cùng transaction).</summary>
internal sealed class AdminAuditLog(AppDbContext db, IHttpContextAccessor http, TimeProvider clock) : IAdminAuditLog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Record(string action, string targetType, string? targetId, object? before = null, object? after = null, string? reason = null)
    {
        var context = http.HttpContext;
        var ua = context?.Request.Headers.UserAgent.ToString();
        db.Add(new AdminAuditEntry
        {
            ActorId = context?.User.UserId() ?? Guid.Empty,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Before = before is null ? null : JsonSerializer.Serialize(before, Json),
            After = after is null ? null : JsonSerializer.Serialize(after, Json),
            Reason = reason is { Length: > 500 } ? reason[..500] : reason,
            At = clock.GetUtcNow(),
            Ip = context?.Connection.RemoteIpAddress?.ToString(),
            UserAgent = ua is { Length: > 300 } ? ua[..300] : string.IsNullOrEmpty(ua) ? null : ua,
        });
    }
}

public sealed record AuditRowDto(
    long Id, DateTimeOffset At, Guid ActorId, string ActorName, string ActorUsername, string Action, string TargetType, string? TargetId,
    JsonElement? Before, JsonElement? After, string? Reason, string? Ip);

public sealed record AuditPage(IReadOnlyList<AuditRowDto> Items, long? NextBefore);

internal sealed class AdminAuditQueries(AppDbContext db, IUserLookup users)
{
    private const int PageSize = 50;

    /// <param name="before">Con trỏ: Id dòng cuối của trang trước (keyset, mới trước).</param>
    public async Task<AuditPage> GetAsync(Guid? actor, string? action, string? targetType, string? targetId, long? before, CancellationToken ct)
    {
        var query = db.Set<AdminAuditEntry>().AsNoTracking();
        if (actor is { } a)
        {
            query = query.Where(x => x.ActorId == a);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(x => x.Action.StartsWith(action));
        }

        if (!string.IsNullOrWhiteSpace(targetType))
        {
            query = query.Where(x => x.TargetType == targetType);
        }

        if (!string.IsNullOrWhiteSpace(targetId))
        {
            query = query.Where(x => x.TargetId == targetId);
        }

        if (before is { } b)
        {
            query = query.Where(x => x.Id < b);
        }

        var rows = await query.OrderByDescending(x => x.Id).Take(PageSize + 1).ToListAsync(ct);
        var more = rows.Count > PageSize;
        rows = rows.Take(PageSize).ToList();
        var actors = await users.GetManyAsync(rows.Select(r => r.ActorId).Distinct().ToList(), ct);
        var items = rows.Select(r =>
        {
            var u = actors.GetValueOrDefault(r.ActorId);
            return new AuditRowDto(r.Id, r.At, r.ActorId, u?.DisplayName ?? (r.ActorId == Guid.Empty ? "Hệ thống" : "?"), u?.Username ?? string.Empty,
                r.Action, r.TargetType, r.TargetId, Parse(r.Before), Parse(r.After), r.Reason, r.Ip);
        }).ToList();
        return new AuditPage(items, more ? items[^1].Id : null);
    }

    private static JsonElement? Parse(string? json) => json is null ? null : JsonDocument.Parse(json).RootElement.Clone();
}

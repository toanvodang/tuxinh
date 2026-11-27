using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TuXinh.SharedKernel.Domain;

namespace TuXinh.Persistence.Outbox;

/// <summary>Khi SaveChanges: gom domain event của các entity đang theo dõi thành dòng outbox (cùng transaction).</summary>
internal sealed class DomainEventsToOutboxInterceptor(IBackgroundJobClient jobs, TimeProvider clock) : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private bool _hasNewMessages;

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
        {
            AddOutboxMessages(context);
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } context)
        {
            AddOutboxMessages(context);
        }

        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        TriggerDispatch();
        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        TriggerDispatch();
        return base.SavedChanges(eventData, result);
    }

    private void AddOutboxMessages(DbContext context)
    {
        var sources = context.ChangeTracker.Entries<IHasDomainEvents>()
            .Select(e => e.Entity)
            .Where(e => e.DomainEvents.Count > 0)
            .ToList();

        foreach (var source in sources)
        {
            foreach (var domainEvent in source.DomainEvents)
            {
                var type = domainEvent.GetType();
                context.Set<OutboxMessage>().Add(new OutboxMessage
                {
                    Type = $"{type.FullName}, {type.Assembly.GetName().Name}",
                    Payload = JsonSerializer.Serialize(domainEvent, type, Json),
                    OccurredAt = clock.GetUtcNow(),
                });
                _hasNewMessages = true;
            }

            source.ClearDomainEvents();
        }
    }

    // Đường nhanh: phát ngay sau khi commit. Nếu bước này lỗi, job định kỳ mỗi phút vẫn quét lại outbox.
    private void TriggerDispatch()
    {
        if (!_hasNewMessages)
        {
            return;
        }

        _hasNewMessages = false;
        try
        {
            jobs.Enqueue<OutboxDispatcher>(d => d.DispatchPendingAsync(CancellationToken.None));
        }
        catch (Exception)
        {
            // Bỏ qua: dữ liệu đã commit, outbox sẽ được job định kỳ xử lý.
        }
    }
}

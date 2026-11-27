using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TuXinh.SharedKernel.Domain;

namespace TuXinh.Persistence.Outbox;

/// <summary>Xử lý một loại sự kiện. Module nào quan tâm thì đăng ký handler; không gọi chéo module trực tiếp.</summary>
public interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken ct);
}

/// <summary>
/// Đọc outbox và gọi handler. Chạy bằng Hangfire (đường nhanh sau commit + định kỳ mỗi phút).
/// FOR UPDATE SKIP LOCKED cho phép nhiều worker/nhiều server chạy cùng lúc mà không xử lý trùng.
/// Handler phải idempotent: một sự kiện có thể được phát lại nếu lỗi giữa chừng.
/// </summary>
public sealed class OutboxDispatcher(AppDbContext db, IServiceProvider services, TimeProvider clock, ILogger<OutboxDispatcher> logger)
{
    private const int BatchSize = 50;
    private const int MaxAttempts = 10;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task DispatchPendingAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var messages = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM infra.outbox_messages
                WHERE processed_at IS NULL AND attempts < {MaxAttempts}
                ORDER BY occurred_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        foreach (var message in messages)
        {
            try
            {
                await DispatchAsync(message, ct);
                message.ProcessedAt = clock.GetUtcNow();
                message.LastError = null;
            }
            catch (Exception ex)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
                logger.LogError(ex, "Outbox message {MessageId} ({Type}) failed, attempt {Attempt}", message.Id, message.Type, message.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task DispatchAsync(OutboxMessage message, CancellationToken ct)
    {
        var eventType = Type.GetType(message.Type)
            ?? throw new InvalidOperationException($"Unknown event type {message.Type}");
        var domainEvent = JsonSerializer.Deserialize(message.Payload, eventType, Json)
            ?? throw new InvalidOperationException("Empty payload");

        var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(eventType);
        foreach (var handler in services.GetServices(handlerType))
        {
            var method = handlerType.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.HandleAsync))!;
            await (Task)method.Invoke(handler, [domainEvent, ct])!;
        }
    }
}

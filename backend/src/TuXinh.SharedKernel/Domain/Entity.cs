namespace TuXinh.SharedKernel.Domain;

/// <summary>Sự kiện nghiệp vụ. Được ghi vào outbox cùng transaction với dữ liệu, rồi phát đi bằng background job.</summary>
public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}

public interface IHasDomainEvents
{
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}

/// <summary>
/// Entity gốc. Id dùng UUID v7: tăng dần theo thời gian (index B-tree gọn) nhưng không đoán được như số tự tăng,
/// nên lộ ra URL/API không bị dò lần lượt.
/// </summary>
public abstract class Entity : IHasDomainEvents
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public Guid Id { get; protected set; } = Guid.CreateVersion7();

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();
}

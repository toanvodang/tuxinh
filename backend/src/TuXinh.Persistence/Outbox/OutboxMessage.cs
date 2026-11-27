using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TuXinh.Persistence.Outbox;

/// <summary>
/// Transactional outbox: sự kiện nghiệp vụ (tin đã bán, tin được duyệt, sau này: đơn hàng, thanh toán...)
/// được ghi cùng transaction với dữ liệu, rồi job nền phát đi. Không mất sự kiện khi app chết giữa chừng.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Type { get; init; }
    public required string Payload { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.ToTable("outbox_messages", "infra");
        b.HasKey(x => x.Id);
        b.Property(x => x.Type).HasMaxLength(300);
        b.Property(x => x.Payload).HasColumnType("jsonb");
        b.Property(x => x.LastError).HasMaxLength(2000);
        // Index một phần: chỉ chứa dòng chưa xử lý, luôn nhỏ dù bảng lớn dần.
        b.HasIndex(x => x.OccurredAt).HasFilter("processed_at IS NULL");
    }
}

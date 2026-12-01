using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Contracts;
using TuXinh.Persistence;
using TuXinh.Persistence.Outbox;

namespace TuXinh.Modules.Listings.Infrastructure;

/// <summary>
/// Tài khoản bị khoá → tin đang hiển thị của người đó tạm ẩn (lý do "seller_locked"); mở khoá → hiện lại đúng những tin đó.
/// Chạy qua outbox (cùng transaction với thao tác khoá). Idempotent: chạy lại không đổi kết quả.
/// </summary>
internal sealed class AccountEventHandlers(AppDbContext db, TimeProvider clock)
    : IDomainEventHandler<UserLocked>, IDomainEventHandler<UserUnlocked>
{
    public async Task HandleAsync(UserLocked e, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Set<Listing>()
            .Where(l => l.SellerId == e.UserId && l.Status == ListingStatus.Active)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Status, ListingStatus.Suspended)
                .SetProperty(l => l.HoldReason, HoldReasons.SellerLocked)
                .SetProperty(l => l.UpdatedAt, now), ct);
    }

    public async Task HandleAsync(UserUnlocked e, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // Hết hạn trong lúc bị khoá → "Hết hạn" (người bán bấm "Còn hàng"), còn hạn → hiển thị lại.
        await db.Set<Listing>()
            .Where(l => l.SellerId == e.UserId && l.Status == ListingStatus.Suspended && l.HoldReason == HoldReasons.SellerLocked)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Status, l => l.ExpiresAt != null && l.ExpiresAt <= now ? ListingStatus.Expired : ListingStatus.Active)
                .SetProperty(l => l.HoldReason, (string?)null)
                .SetProperty(l => l.UpdatedAt, now), ct);
    }
}

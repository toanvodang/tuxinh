import Link from "next/link";
import { formatDistance, formatPrice, timeAgo } from "@/lib/format";
import { listingPath } from "@/lib/site";
import type { ListingCard as Card } from "@/lib/types";
import { HangerIcon, HeartIcon } from "./Icons";

/**
 * Thẻ tin (mục 5.2): ảnh 3:4, tình trạng, tiêu đề, giá, size · khu vực · khoảng cách, "Làm mới … trước".
 * Dùng được ở cả Server Component (trang) và Client Component ("Xem thêm").
 */
export function ListingCard({ card, eager = false }: { card: Card; eager?: boolean }) {
  const href = listingPath(card);
  const meta = [card.size && `Size ${card.size}`, card.provinceName, formatDistance(card.distanceKm)].filter(Boolean).join(" · ");
  const sold = card.status === "Sold";

  return (
    <article className={`card${sold ? " is-sold" : ""}`}>
      <div className="card-media">
        {(sold || card.condition) && <span className="badge">{sold ? "Đã bán" : card.condition}</span>}
        {card.coverUrl ? (
          // Ảnh đã resize sẵn trên R2 (WebP ~800px); không qua bộ tối ưu ảnh của Next.
          // eslint-disable-next-line @next/next/no-img-element
          <img src={card.coverUrl} alt={card.title} loading={eager ? "eager" : "lazy"} decoding="async" fetchPriority={eager ? "high" : "auto"} width={600} height={800} />
        ) : (
          <div className={`placeholder ph-${(card.seq % 6) + 1}`} role="img" aria-label="Chưa có ảnh">
            <HangerIcon size={64} strokeWidth={1.4} />
          </div>
        )}
      </div>
      {/* Lưu tin cần đăng nhập (mốc 6). */}
      <Link href={`/dang-nhap?next=${encodeURIComponent(href)}`} className="card-fav" aria-label={`Lưu tin ${card.title}`} rel="nofollow">
        <HeartIcon size={20} />
      </Link>
      <h3 className="card-title">
        <Link href={href}>{card.title}</Link>
      </h3>
      <div className="card-price">{formatPrice(card.price)}</div>
      {meta && <div className="card-meta">{meta}</div>}
      <div className="card-time">Làm mới {timeAgo(card.bumpedAt)}</div>
    </article>
  );
}

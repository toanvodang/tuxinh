import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { cache } from "react";
import { ShieldIcon } from "@/components/Icons";
import { ListingCard } from "@/components/ListingCard";
import { LoadMore } from "@/components/LoadMore";
import { ReportButton } from "@/components/ReportButton";
import { SellerActions } from "@/components/SellerActions";
import { api } from "@/lib/api";
import { formatMonthYear } from "@/lib/format";
import { pageOpenGraph } from "@/lib/site";

// Trang người bán /shop/{username} (mục 6.3): thông tin công khai + tin đang đăng. Không có SĐT/email.
// ISR 60 giây như trang tin.
export const revalidate = 60;

export async function generateStaticParams() {
  return []; // Không dựng sẵn lúc build; mỗi shop được tạo theo yêu cầu rồi cache.
}

const getSeller = cache((username: string) => (/^[a-z0-9-]{1,40}$/.test(username) ? api.seller(username) : Promise.resolve(null)));

export async function generateMetadata({ params }: PageProps<"/shop/[username]">): Promise<Metadata> {
  const seller = await getSeller((await params).username);
  if (!seller) return { title: "Không tìm thấy người bán", robots: { index: false } };
  const title = `${seller.displayName} – tủ đồ pass`;
  const description = seller.bio?.slice(0, 160) ?? `${seller.activeListings} món đang pass của ${seller.displayName}.`;
  return {
    title,
    description,
    alternates: { canonical: `/shop/${seller.username}` },
    openGraph: pageOpenGraph({ title, description, path: `/shop/${seller.username}` }),
    // Shop chưa có tin nào là trang mỏng: không cho index.
    robots: { index: seller.activeListings > 0, follow: true },
  };
}

export default async function ShopPage({ params }: PageProps<"/shop/[username]">) {
  const { username } = await params;
  const seller = await getSeller(username);
  if (!seller) notFound();

  const query = new URLSearchParams({ seller: seller.username, limit: "24" });
  const page = await api.search(query);
  const items = page?.items ?? [];

  return (
    <div className="container">
      <section className="shop-head" aria-label="Người bán">
        <div className="avatar" aria-hidden="true">
          {seller.avatarUrl ? (
            // eslint-disable-next-line @next/next/no-img-element -- ảnh 256px đã xử lý sẵn
            <img src={seller.avatarUrl} alt="" className="avatar-img" />
          ) : (
            seller.displayName.trim().charAt(0).toUpperCase()
          )}
        </div>
        <div style={{ flex: 1, minWidth: 0 }}>
          <h1>{seller.displayName}</h1>
          {(seller.phoneVerified || seller.isFoundingSeller) && (
            <div className="seller-badges">
              {seller.phoneVerified && (
                <span className="verified">
                  <ShieldIcon size={16} /> Đã xác thực SĐT
                </span>
              )}
              {seller.isFoundingSeller && <span className="verified">★ Shop sáng lập</span>}
            </div>
          )}
          <p className="muted" style={{ margin: "4px 0 0" }}>
            {seller.provinceName ? `${seller.provinceName} · ` : ""}Tham gia từ {formatMonthYear(seller.joinedAt)} ·{" "}
            {seller.activeListings} tin đang đăng · {seller.soldListings} đã bán
          </p>
          {seller.bio && <p className="shop-bio">{seller.bio}</p>}
          <SellerActions username={seller.username} variant="shop" />
          <div className="action-links">
            <ReportButton target={{ username: seller.username }} label="Báo cáo người bán" />
          </div>
        </div>
      </section>

      {seller.buyerWarningLevel === "strong" && (
        <div className="alert alert-strong" role="note" style={{ marginBottom: 24 }}>
          <p>
            <strong>{seller.phoneVerified ? "Người bán mới tham gia." : "Người bán chưa xác thực số điện thoại."}</strong> Kiểm tra hàng
            trước khi trả tiền, không chuyển cọc cho người lạ.
          </p>
        </div>
      )}

      <h2 className="h-section">Đang pass</h2>
      {items.length === 0 ? (
        <p className="muted">{page ? "Người bán chưa có tin nào đang hiển thị." : "Không tải được danh sách tin, vui lòng thử lại."}</p>
      ) : (
        <>
          <div className="grid">
            {items.map((card) => (
              <ListingCard key={card.seq} card={card} />
            ))}
          </div>
          <LoadMore query={query.toString()} initialCursor={page?.nextCursor ?? null} />
        </>
      )}
    </div>
  );
}

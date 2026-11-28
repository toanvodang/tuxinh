import Link from "next/link";
import { Suspense } from "react";
import { api } from "@/lib/api";
import { hasFilters, toApiQuery, type SearchParams } from "@/lib/listingQuery";
import { categoryPath } from "@/lib/site";
import type { CategoryDetail } from "@/lib/types";
import { FilterForm } from "./FilterForm";
import { CloseIcon, FilterIcon } from "./Icons";
import { ListingCard } from "./ListingCard";
import { LoadMore } from "./LoadMore";
import { NearMeButton } from "./NearMeButton";

/** Trang danh sách dùng chung cho danh mục và tìm kiếm. Bộ lọc: thanh trái (desktop), bảng trượt (mobile/tablet). */
export async function ListingBrowser({
  title,
  basePath,
  params,
  category,
}: {
  title: string;
  basePath: string;
  params: SearchParams;
  category?: CategoryDetail | null;
}) {
  const query = toApiQuery(params, category?.category.slug);
  const [page, provinces] = await Promise.all([api.search(query), api.provinces()]);
  const items = page?.items ?? [];
  const attributes = category?.attributes ?? [];
  const filtered = hasFilters(params);

  const filterProps = { action: basePath, params, attributes, provinces: provinces ?? [] };
  // Form dựng lại khi bộ lọc trên URL đổi (vd bấm "Đặt lại"); nếu không, ô đã tick giữ trạng thái cũ.
  const filterKey = query.toString();

  return (
    <div className="container">
      {category && (
        <nav aria-label="Đường dẫn">
          <ol className="breadcrumb">
            <li>
              <Link href="/">Trang chủ</Link>
            </li>
            {category.breadcrumb.map((c, i) => {
              const last = i === category.breadcrumb.length - 1;
              const href = categoryPath(category.breadcrumb.slice(0, i + 1).map((x) => x.slug));
              return <li key={c.id}>{last ? <span aria-current="page">{c.name}</span> : <Link href={href}>{c.name}</Link>}</li>;
            })}
          </ol>
        </nav>
      )}

      {category && category.children.length > 0 && (
        <nav className="chip-row" aria-label="Danh mục con" style={{ paddingTop: 0 }}>
          {category.children.map((c) => (
            <Link key={c.id} href={categoryPath([...category.breadcrumb.map((b) => b.slug), c.slug])} className="chip">
              {c.name}
            </Link>
          ))}
        </nav>
      )}

      <div className="list-layout" style={{ marginTop: category ? 8 : 24 }}>
        <aside className="filter-aside only-desktop">
          <FilterForm key={filterKey} {...filterProps} idPrefix="aside" autoSubmit />
        </aside>

        <section aria-labelledby="list-title">
          <div className="list-head">
            <div>
              <h1 id="list-title">{title}</h1>
              {filtered && <p className="list-sub">Đang áp dụng bộ lọc</p>}
            </div>
            <div style={{ display: "flex", gap: 10, alignItems: "flex-start" }}>
              <Suspense>
                <NearMeButton />
              </Suspense>
              <details className="filter-sheet hide-desktop">
                <summary className="btn btn-outline">
                  <FilterIcon size={18} /> Bộ lọc
                </summary>
                <div className="filter-sheet-panel" role="dialog" aria-label="Bộ lọc">
                  <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", padding: "8px 20px 0" }}>
                    <strong style={{ fontSize: 20 }}>Bộ lọc</strong>
                    <span className="muted" style={{ display: "inline-flex", alignItems: "center", gap: 4 }}>
                      <CloseIcon size={18} /> Bấm ngoài để đóng
                    </span>
                  </div>
                  <FilterForm key={filterKey} {...filterProps} idPrefix="sheet" />
                </div>
              </details>
            </div>
          </div>

          {page == null ? (
            <p className="empty">Không tải được danh sách, vui lòng thử lại sau ít phút.</p>
          ) : items.length === 0 ? (
            <p className="empty">Chưa có tin phù hợp. Thử bỏ bớt bộ lọc hoặc mở rộng khu vực.</p>
          ) : (
            <>
              <div className="grid">
                {items.map((card, i) => (
                  <ListingCard key={card.seq} card={card} eager={i < 2} />
                ))}
              </div>
              <LoadMore query={query.toString()} initialCursor={page.nextCursor} />
            </>
          )}
        </section>
      </div>
    </div>
  );
}

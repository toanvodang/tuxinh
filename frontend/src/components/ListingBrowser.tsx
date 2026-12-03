import Link from "next/link";
import { Suspense } from "react";
import { api } from "@/lib/api";
import { first, hasActiveFilters, toApiQuery, type SearchParams } from "@/lib/listingQuery";
import { categoryPath } from "@/lib/site";
import type { CategoryDetail } from "@/lib/types";
import { EmptyResults } from "./EmptyResults";
import { FilterForm } from "./FilterForm";
import { FilterSheet } from "./FilterSheet";
import { ListingCard } from "./ListingCard";
import { LoadMore } from "./LoadMore";
import { NearMeButton } from "./NearMeButton";
import { SearchTracker } from "./SearchTracker";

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
  const filtered = hasActiveFilters(params);

  const filterProps = { action: basePath, params, attributes, provinces: provinces ?? [] };
  // Đổi khi bộ lọc trên URL đổi: dựng lại bảng lọc mobile (đóng lại), bỏ các tin đã "Xem thêm".
  const filterKey = query.toString();
  // Chỉ trang tìm kiếm có từ khoá, chỉ trang đầu (Xem thêm không tính thêm lượt tìm).
  const q = first(params, "q")?.trim() ?? "";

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

      {q && page != null && <SearchTracker q={q} hasResults={items.length > 0} filtered={filtered || !!category} />}

      <div className="list-layout" style={{ marginTop: category ? 8 : 24 }}>
        <aside className="filter-aside only-desktop">
          {/* Không gắn key: form tự quyết khi nào dựng lại (xem FilterFormShell) để ô đang gõ không mất focus. */}
          <FilterForm {...filterProps} idPrefix="aside" autoSubmit />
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
              {/* key: bộ lọc trên URL đổi → dựng lại bảng ở trạng thái đóng (lưới an toàn khi chạy không JS / JS lỗi). */}
              <FilterSheet key={filterKey}>
                <FilterForm {...filterProps} idPrefix="sheet" />
              </FilterSheet>
            </div>
          </div>

          {page == null ? (
            <p className="empty">Không tải được danh sách, vui lòng thử lại sau ít phút.</p>
          ) : items.length === 0 ? (
            <EmptyResults
              basePath={basePath}
              params={params}
              attributes={attributes}
              provinces={provinces ?? []}
              categories={(await api.categories()) ?? []}
              currentCategorySlug={category?.breadcrumb[0]?.slug}
            />
          ) : (
            <>
              <div className="grid">
                {items.map((card, i) => (
                  <ListingCard key={card.seq} card={card} eager={i < 2} />
                ))}
              </div>
              {/* key: đổi bộ lọc thì bỏ các tin đã "Xem thêm" của bộ lọc cũ. */}
              <LoadMore key={filterKey} query={filterKey} initialCursor={page.nextCursor} />
            </>
          )}
        </section>
      </div>
    </div>
  );
}

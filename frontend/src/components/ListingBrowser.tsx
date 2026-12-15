import Link from "next/link";
import { Suspense } from "react";
import { api } from "@/lib/api";
import { criteriaQuery, first, hasActiveFilters, selected, toApiQuery, type SearchParams } from "@/lib/listingQuery";
import { categoryPath } from "@/lib/site";
import type { CategoryDetail } from "@/lib/types";
import { EmptyResults } from "./EmptyResults";
import { FilterForm } from "./FilterForm";
import { FilterSheet } from "./FilterSheet";
import { ListingCard } from "./ListingCard";
import { LoadMore } from "./LoadMore";
import { NearMeButton } from "./NearMeButton";
import { SaveSearchButton } from "./SaveSearchButton";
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
  const province = first(params, "province");
  const [page, provinces, wards, site] = await Promise.all([
    api.search(query),
    api.provinces(),
    province && /^[a-z0-9-]{1,80}$/.test(province) ? api.wards(province) : Promise.resolve(null),
    api.site(),
  ]);
  const items = page?.items ?? [];
  const attributes = category?.attributes ?? [];
  const filtered = hasActiveFilters(params);

  const categorySlug = category?.category.slug;
  // Chế độ chỉ shop đăng: mọi tin đều của shop → bỏ lọc "ảnh thật", "người bán đã xác thực".
  const shopMode = !(site?.postingOpen ?? false);
  const filterProps = { action: basePath, params, attributes, provinces: provinces ?? [], wards: wards ?? [], categorySlug, shopMode };
  // Đổi khi bộ lọc trên URL đổi: dựng lại bảng lọc mobile (đóng lại), bỏ các tin đã "Xem thêm".
  const filterKey = query.toString();
  // Chỉ trang tìm kiếm có từ khoá, chỉ trang đầu (Xem thêm không tính thêm lượt tìm).
  const q = first(params, "q")?.trim() ?? "";
  const fuzzy = page?.fuzzy ?? false;
  const saveName = searchName(params, category?.category.name, provinces?.find((p) => p.code === province)?.name);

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

      {/* Kết quả gần đúng vẫn tính là "không ra": nhu cầu thật chưa có hàng khớp (dashboard mục 7.5). */}
      {q && page != null && <SearchTracker q={q} hasResults={items.length > 0 && !fuzzy} filtered={filtered || !!category} />}

      <div className={`list-layout${category ? " after-nav" : ""}`}>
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
            {/* Một hàng nút: trên mobile mọi thứ phía trên lưới tin phải gọn để thấy tin ngay màn hình đầu. */}
            <div className="list-actions">
              <Suspense>
                <NearMeButton />
              </Suspense>
              {/* key: bộ lọc trên URL đổi → dựng lại bảng ở trạng thái đóng (lưới an toàn khi chạy không JS / JS lỗi). */}
              <FilterSheet key={filterKey}>
                <FilterForm {...filterProps} idPrefix="sheet" />
              </FilterSheet>
              <Suspense>
                <SaveSearchButton apiQuery={criteriaQuery(query).toString()} name={saveName} />
              </Suspense>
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
              {fuzzy && (
                <p className="notice" role="status">
                  Không có tin đúng với “{q}”. Đang hiện các tin gần giống — có thể bạn gõ nhầm?
                </p>
              )}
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

/** Tên gợi ý khi lưu tìm kiếm: “váy hoa” · Đầm · Hà Nội · size M, L · ≤ 300k. */
function searchName(params: SearchParams, categoryName?: string, provinceName?: string): string {
  const parts: string[] = [];
  const q = first(params, "q")?.trim();
  if (q) parts.push(`“${q}”`);
  if (categoryName) parts.push(categoryName);
  if (provinceName) parts.push(provinceName);
  const sizes = [...selected(params, "a.size"), ...selected(params, "a.shoe_size")];
  if (sizes.length) parts.push(`size ${sizes.join(", ")}`);
  const k = (v?: string) => (v && /^[0-9]+$/.test(v) ? `${Math.round(Number(v) / 1000)}k` : null);
  const lo = k(first(params, "priceMin"));
  const hi = k(first(params, "priceMax"));
  if (lo && hi) parts.push(`${lo}–${hi}`);
  else if (hi) parts.push(`≤ ${hi}`);
  else if (lo) parts.push(`≥ ${lo}`);
  const name = parts.join(" · ") || "Tất cả tin";
  return name.length > 80 ? `${name.slice(0, 79)}…` : name;
}

import Link from "next/link";
import { formatPrice } from "@/lib/format";
import { cleanFilterParams, selected, type SearchParams } from "@/lib/listingQuery";
import { categoryPath } from "@/lib/site";
import type { AttributeDto, CategoryTreeNode, Province } from "@/lib/types";
import { DEFAULT_CONDITIONS } from "./FilterForm";
import { CloseIcon } from "./Icons";

type Chip = { label: string; href: string };

/** Tham số URL dạng phẳng; giá trị "M,L" của a.* tách thành từng giá trị để bỏ riêng từng cái. */
function flatten(params: SearchParams): [string, string][] {
  const out: [string, string][] = [];
  for (const [k, v] of Object.entries(params)) {
    if (k === "cursor") continue;
    for (const x of Array.isArray(v) ? v : v != null ? [v] : []) {
      if (k.startsWith("a.")) for (const part of x.split(",")) out.push([k, part.trim()]);
      else out.push([k, x]);
    }
  }
  return out;
}

function hrefWithout(base: string, entries: [string, string][], drop: (k: string, v: string) => boolean): string {
  const qs = cleanFilterParams(entries.filter(([k, v]) => !drop(k, v))).params;
  return qs.size ? `${base}?${qs}` : base;
}

/** Các bộ lọc đang dùng, mỗi cái một chip bấm để bỏ riêng. */
function activeChips(base: string, params: SearchParams, attributes: AttributeDto[], provinces: Province[]): Chip[] {
  const entries = flatten(params);
  const has = (k: string) => entries.some(([key, v]) => key === k && v.trim() !== "");
  const get = (k: string) => entries.find(([key]) => key === k)?.[1];
  const chips: Chip[] = [];

  if (has("lat")) {
    const r = get("radiusKm");
    chips.push({ label: `Gần tôi${r ? ` (${r} km)` : ""}`, href: hrefWithout(base, entries, (k) => ["lat", "lng", "radiusKm"].includes(k)) });
  }
  const province = provinces.find((p) => p.code === get("province"));
  if (province) chips.push({ label: province.name, href: hrefWithout(base, entries, (k) => k === "province" || k === "ward") });

  if (has("priceMin") || has("priceMax")) {
    const lo = Number(get("priceMin"));
    const hi = Number(get("priceMax"));
    const label =
      has("priceMin") && has("priceMax")
        ? `${formatPrice(Math.min(lo, hi))} – ${formatPrice(Math.max(lo, hi))}`
        : has("priceMin")
          ? `Từ ${formatPrice(lo)}`
          : `Đến ${formatPrice(hi)}`;
    chips.push({ label, href: hrefWithout(base, entries, (k) => k === "priceMin" || k === "priceMax") });
  }

  if (get("photos") === "1") chips.push({ label: "Có ảnh thật", href: hrefWithout(base, entries, (k) => k === "photos") });

  for (const key of new Set(entries.map(([k]) => k).filter((k) => k.startsWith("a.")))) {
    const code = key.slice(2);
    const options = attributes.find((a) => a.code === code)?.options ?? (code === "condition" ? DEFAULT_CONDITIONS : []);
    for (const value of selected(params, key)) {
      const label = options.find((o) => o.value === value)?.label ?? (value === "FREE" ? "Freesize" : value);
      chips.push({
        label: code === "size" || code === "shoe_size" ? `Size ${label}` : label,
        href: hrefWithout(base, entries, (k, v) => k === key && v === value),
      });
    }
  }

  for (const code of new Set(entries.map(([k]) => /^r\.([a-z0-9_]+)\.(min|max)$/.exec(k)?.[1]).filter(Boolean) as string[])) {
    const lo = get(`r.${code}.min`);
    const hi = get(`r.${code}.max`);
    if (!lo && !hi) continue;
    const attr = attributes.find((a) => a.code === code);
    const name = attr?.name ?? (code === "waist_cm" ? "Vòng eo" : code);
    const unit = attr?.unit ?? (code.endsWith("_cm") ? "cm" : "");
    chips.push({
      label: `${name} ${lo ?? ""}–${hi ?? ""}${unit ? ` ${unit}` : ""}`,
      href: hrefWithout(base, entries, (k) => k.startsWith(`r.${code}.`)),
    });
  }
  return chips;
}

/**
 * Không có tin phù hợp: thay vì một dòng chữ, cho người dùng lối đi tiếp —
 * bỏ từng bộ lọc, xoá hết bộ lọc (giữ từ khoá), hoặc xem danh mục khác.
 */
export function EmptyResults({
  basePath,
  params,
  attributes,
  provinces,
  categories,
  currentCategorySlug,
}: {
  basePath: string;
  params: SearchParams;
  attributes: AttributeDto[];
  provinces: Province[];
  categories: CategoryTreeNode[];
  currentCategorySlug?: string;
}) {
  const chips = activeChips(basePath, params, attributes, provinces);
  const q = selected(params, "q")[0];
  const clearHref = q ? `${basePath}?${new URLSearchParams({ q })}` : basePath;
  const suggestions = categories.filter((c) => c.slug !== currentCategorySlug).slice(0, 8);

  return (
    <div className="empty empty-rich">
      <p className="empty-title">Chưa có tin phù hợp</p>
      <p>
        {chips.length > 0
          ? "Thử bỏ bớt bộ lọc, mở rộng khu vực hoặc khoảng giá."
          : q
            ? "Thử từ khoá ngắn hơn hoặc gõ tên món đồ khác."
            : "Danh mục này chưa có tin. Xem thử các danh mục khác nhé."}
      </p>

      {chips.length > 0 && (
        <>
          <ul className="empty-chips" aria-label="Bộ lọc đang dùng">
            {chips.map((c) => (
              <li key={c.href + c.label}>
                <Link href={c.href} className="chip is-active" scroll={false} aria-label={`Bỏ lọc ${c.label}`}>
                  {c.label} <CloseIcon size={16} />
                </Link>
              </li>
            ))}
          </ul>
          <Link href={clearHref} className="btn btn-primary" scroll={false}>
            Xoá bộ lọc
          </Link>
        </>
      )}

      {suggestions.length > 0 && (
        <nav aria-label="Gợi ý danh mục" className="empty-suggest">
          <p>Hoặc xem các danh mục:</p>
          <div className="chip-row" style={{ justifyContent: "center", flexWrap: "wrap", padding: 0 }}>
            {suggestions.map((c) => (
              <Link key={c.slug} href={categoryPath([c.slug])} className="chip">
                {c.name}
              </Link>
            ))}
          </div>
        </nav>
      )}
    </div>
  );
}

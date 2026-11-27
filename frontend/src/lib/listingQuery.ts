export type SearchParams = Record<string, string | string[] | undefined>;

const PASS_THROUGH = ["q", "province", "ward", "priceMin", "priceMax", "sort", "photos", "lat", "lng", "radiusKm"] as const;

function values(v: string | string[] | undefined): string[] {
  if (v == null) return [];
  return (Array.isArray(v) ? v : [v]).flatMap((x) => x.split(",")).map((x) => x.trim()).filter(Boolean);
}

/**
 * Chuyển tham số trên URL của web sang query của API.
 * Web dùng r.waist_cm.min / r.waist_cm.max (2 ô nhập của form GET), API nhận r.waist_cm=64-70.
 */
export function toApiQuery(params: SearchParams, categorySlug?: string, limit = 24): URLSearchParams {
  const q = new URLSearchParams();
  if (categorySlug) q.set("category", categorySlug);

  for (const key of PASS_THROUGH) {
    const v = values(params[key])[0];
    if (v) q.set(key, v);
  }

  const ranges = new Map<string, { min?: string; max?: string }>();
  for (const [key, raw] of Object.entries(params)) {
    if (key.startsWith("a.")) {
      const list = values(raw);
      if (list.length) q.set(key, list.join(","));
    } else if (key.startsWith("r.")) {
      const m = /^r\.([a-z0-9_]+)\.(min|max)$/.exec(key);
      const v = values(raw)[0];
      if (m && v && /^\d{1,4}(\.\d+)?$/.test(v)) {
        const r = ranges.get(m[1]) ?? {};
        r[m[2] as "min" | "max"] = v;
        ranges.set(m[1], r);
      }
    }
  }
  for (const [code, r] of ranges) q.set(`r.${code}`, `${r.min ?? ""}-${r.max ?? ""}`);

  q.set("limit", String(limit));
  return q;
}

/** Có bộ lọc nào ngoài danh mục không — trang lọc phụ đặt noindex (mục 3.2). */
export function hasFilters(params: SearchParams): boolean {
  return Object.entries(params).some(([k, v]) => k !== "utm_source" && !k.startsWith("utm_") && values(v).length > 0);
}

export function selected(params: SearchParams, key: string): string[] {
  return values(params[key]);
}

export function first(params: SearchParams, key: string): string | undefined {
  return values(params[key])[0];
}

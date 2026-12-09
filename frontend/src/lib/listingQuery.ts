export type SearchParams = Record<string, string | string[] | undefined>;

const PASS_THROUGH = ["q", "province", "ward", "priceMin", "priceMax", "sort", "photos", "verified", "freeship", "lat", "lng", "radiusKm"] as const;

/** Hình thức giao hàng (khớp DeliveryCodes bên API). */
// short: nhãn gọn cho nút trong bộ lọc (cột lọc desktop chỉ ~240px; nhãn dài sát viền / xuống dòng).
export const DELIVERY_OPTIONS = [
  { value: "meetup", label: "Gặp trực tiếp", short: "Gặp trực tiếp" },
  { value: "cod", label: "Ship COD", short: "Ship COD" },
  { value: "prepaid", label: "Ship, chuyển khoản trước", short: "Chuyển khoản trước" },
] as const;

export const SHIPPING_FEE_OPTIONS = [
  { value: "buyer", label: "Người mua trả" },
  { value: "seller", label: "Người bán trả (freeship)" },
  { value: "negotiable", label: "Thoả thuận" },
] as const;

function values(v: string | string[] | undefined): string[] {
  if (v == null) return [];
  return (Array.isArray(v) ? v : [v]).flatMap((x) => x.split(",")).map((x) => x.trim()).filter(Boolean);
}

const num = (v: string | undefined) => (v != null && v !== "" && !Number.isNaN(Number(v)) ? Number(v) : null);

/** Cặp ô Từ/Đến bị nhập ngược (vd giá từ 1.000.000 đến 200.000) → đổi chỗ, khỏi ra "Chưa có tin phù hợp" vô lý. */
function rangePairs(keys: Iterable<string>): [string, string][] {
  const pairs: [string, string][] = [];
  for (const k of keys) {
    if (k === "priceMin") pairs.push(["priceMin", "priceMax"]);
    const m = /^(r\.[a-z0-9_]+)\.min$/.exec(k);
    if (m) pairs.push([k, `${m[1]}.max`]);
  }
  return pairs;
}

/**
 * Tham số bộ lọc gọn để đưa lên URL: bỏ ô trống, bỏ sắp xếp mặc định, đảo cặp Từ/Đến nếu ngược.
 * Link chia sẻ qua Zalo/Facebook ngắn, không dính "&priceMin=&priceMax=".
 */
export function cleanFilterParams(entries: Iterable<[string, string]>): { params: URLSearchParams; swapped: boolean } {
  const out = new URLSearchParams();
  let swapped = false;
  for (const [k, raw] of entries) {
    const v = raw.trim();
    if (!v || (k === "sort" && v === "newest")) continue;
    out.append(k, v);
  }
  for (const [lo, hi] of rangePairs([...out.keys()])) {
    const a = num(out.get(lo) ?? undefined);
    const b = num(out.get(hi) ?? undefined);
    if (a != null && b != null && a > b) {
      out.set(lo, String(b));
      out.set(hi, String(a));
      swapped = true;
    }
  }
  return { params: out, swapped };
}

/** Khoá so sánh bộ lọc, không phụ thuộc thứ tự tham số (server và client tự dựng ra cùng một chuỗi). */
export function filterStateKey(p: URLSearchParams): string {
  return [...p.entries()]
    .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(v)}`)
    .sort()
    .join("&");
}

/** Khoá bộ lọc của URL hiện tại, dựng ở server từ searchParams. */
export function urlFilterKey(params: SearchParams): string {
  const entries: [string, string][] = [];
  for (const [k, v] of Object.entries(params)) for (const x of Array.isArray(v) ? v : v != null ? [v] : []) entries.push([k, x]);
  return filterStateKey(cleanFilterParams(entries).params);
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

  // Nhiều ô tích cùng tên (delivery=meetup&delivery=cod) → API nhận delivery=meetup,cod.
  const known = new Set<string>(DELIVERY_OPTIONS.map((o) => o.value));
  const delivery = [...new Set(values(params.delivery))].filter((v) => known.has(v));
  if (delivery.length) q.set("delivery", delivery.join(","));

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
  for (const [code, r] of ranges) {
    const [lo, hi] = num(r.min) != null && num(r.max) != null && Number(r.min) > Number(r.max) ? [r.max, r.min] : [r.min, r.max];
    q.set(`r.${code}`, `${lo ?? ""}-${hi ?? ""}`);
  }

  // Giá nhập ngược (form gửi khi chưa có JS, hoặc link gõ tay) → đổi chỗ như phía client.
  const pMin = num(q.get("priceMin") ?? undefined);
  const pMax = num(q.get("priceMax") ?? undefined);
  if (pMin != null && pMax != null && pMin > pMax) {
    q.set("priceMin", String(pMax));
    q.set("priceMax", String(pMin));
  }

  q.set("limit", String(limit));
  return q;
}

/** Có bộ lọc nào ngoài danh mục không — trang lọc phụ đặt noindex (mục 3.2). */
export function hasFilters(params: SearchParams): boolean {
  return Object.entries(params).some(([k, v]) => k !== "utm_source" && !k.startsWith("utm_") && values(v).length > 0);
}

/**
 * Có bộ lọc thật sự (để hiện "Đang áp dụng bộ lọc") — khác hasFilters: không tính từ khoá tìm kiếm
 * và sắp xếp mặc định, nếu không trang tìm "dam den" cũng báo đang lọc.
 */
export function hasActiveFilters(params: SearchParams): boolean {
  // Sắp xếp không phải bộ lọc (không bớt tin nào) → đổi sắp xếp không hiện "Đang áp dụng bộ lọc".
  return Object.entries(params).some(([k, v]) => k !== "q" && k !== "sort" && !k.startsWith("utm_") && values(v).length > 0);
}

export function selected(params: SearchParams, key: string): string[] {
  return values(params[key]);
}

export function first(params: SearchParams, key: string): string | undefined {
  return values(params[key])[0];
}

/** URLSearchParams (form, URL) → SearchParams (giữ nhiều giá trị cùng tên, vd nhiều size). */
export function toSearchParams(p: URLSearchParams): SearchParams {
  const out: Record<string, string[]> = {};
  for (const [k, v] of p.entries()) (out[k] ??= []).push(v);
  return out;
}

/** Tham số API là "điều kiện tìm" (không tính sắp xếp, phân trang) — khớp SavedSearchService.Canonical bên API. */
const CRITERIA = new Set([
  "q",
  "category",
  "province",
  "ward",
  "priceMin",
  "priceMax",
  "photos",
  "verified",
  "delivery",
  "freeship",
  "lat",
  "lng",
  "radiusKm",
]);

/** Khoá so sánh 2 bộ lọc phía API (đã giải mã, sắp theo tên): biết trang đang xem đã được lưu hay chưa. */
export function criteriaKey(apiQuery: URLSearchParams | string): string {
  const p = typeof apiQuery === "string" ? new URLSearchParams(apiQuery) : apiQuery;
  const map = new Map<string, string[]>();
  for (const [k, v] of p.entries()) {
    if (!CRITERIA.has(k) && !k.startsWith("a.") && !k.startsWith("r.")) continue;
    const list = values(v);
    if (list.length) map.set(k, [...(map.get(k) ?? []), ...list]);
  }
  return [...map.entries()]
    .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
    .map(([k, v]) => `${k}=${v.join(",")}`)
    .join("&");
}

/** Bỏ limit / cursor / sort: phần API query được lưu khi "Lưu tìm kiếm". */
export function criteriaQuery(apiQuery: URLSearchParams): URLSearchParams {
  const q = new URLSearchParams(apiQuery);
  for (const k of ["limit", "cursor", "sort", "fuzzy"]) q.delete(k);
  return q;
}

import "server-only";
import type {
  CategoryDetail,
  CategoryTreeNode,
  ContentPage,
  HomeFeed,
  ListingDetail,
  ListingSearchPage,
  PageVersionSummary,
  Province,
  SellerProfile,
  SiteContent,
  Ward,
} from "./types";

/**
 * Gọi API từ phía server Next.js (mạng nội bộ, không qua Internet).
 * Mỗi hàm khai báo thời gian cache riêng; Next lưu kết quả và làm mới nền (ISR).
 *
 * Xử lý lỗi — quan trọng cho SEO:
 * - API trả 404 → null (trang hiển thị "không tìm thấy", mã 404).
 * - API lỗi/không chạy → NÉM LỖI (mặc định). Next giữ lại bản trang tốt gần nhất trong cache thay vì lưu
 *   trang trống hoặc 404 giả — tránh Google gỡ tin chỉ vì API trục trặc vài giây.
 * - softFail: dùng cho phần phụ (menu danh mục, danh sách có lọc) — lỗi thì trả null, trang vẫn hiển thị.
 * - Lúc `next build` chưa có API: luôn trả null để build không hỏng; trang được dựng lại khi có người vào.
 */
const API_URL = process.env.API_URL ?? "http://localhost:5080";
const IS_BUILD = process.env.NEXT_PHASE === "phase-production-build";

type FetchOptions = { revalidate: number | false; tags?: string[]; softFail?: boolean };

export class ApiUnavailableError extends Error {}

async function getJson<T>(path: string, { revalidate, tags, softFail = false }: FetchOptions): Promise<T | null> {
  let res: Response;
  try {
    res = await fetch(`${API_URL}/api/v1${path}`, {
      headers: { Accept: "application/json" },
      next: { revalidate, tags },
      signal: AbortSignal.timeout(8000),
    });
  } catch (error) {
    return fail(path, `network: ${(error as Error).message}`, softFail);
  }

  if (res.status === 404) return null;
  if (!res.ok) return fail(path, `HTTP ${res.status}`, softFail);
  return (await res.json()) as T;
}

function fail(path: string, reason: string, softFail: boolean): null {
  if (IS_BUILD) return null;
  console.error(`API ${path} failed: ${reason}`);
  if (softFail) return null;
  throw new ApiUnavailableError(`API ${path} failed: ${reason}`);
}

export const api = {
  // Trang chủ cache 30–60 giây (mục 5.1).
  home: () => getJson<HomeFeed>("/home", { revalidate: 60, tags: ["home"] }),

  // Menu danh mục nằm ở header mọi trang: lỗi thì ẩn menu, không làm hỏng cả trang.
  categories: () => getJson<CategoryTreeNode[]>("/categories", { revalidate: 300, tags: ["catalog"], softFail: true }),

  category: (slug: string) =>
    getJson<CategoryDetail>(`/categories/${encodeURIComponent(slug)}`, { revalidate: 300, tags: ["catalog"] }),

  provinces: () => getJson<Province[]>("/locations/provinces", { revalidate: 3600, tags: ["catalog"], softFail: true }),

  listing: (seq: number) => getJson<ListingDetail>(`/listings/${seq}`, { revalidate: 60, tags: [`listing:${seq}`] }),

  /** Trang người bán: thông tin công khai (danh sách tin lấy qua search với seller=). */
  seller: (username: string) =>
    getJson<SellerProfile>(`/sellers/${encodeURIComponent(username)}`, { revalidate: 60, tags: [`seller:${username}`] }),

  /** Danh sách có lọc: trang noindex, render theo yêu cầu; lỗi thì hiện thông báo thay vì trang lỗi. */
  search: (query: URLSearchParams) =>
    getJson<ListingSearchPage>(`/listings?${query.toString()}`, { revalidate: 30, softFail: true }),

  /** Phường/xã của 1 tỉnh (bộ lọc khu vực, mục 3.2). */
  wards: (provinceCode: string) =>
    getJson<Ward[]>(`/locations/provinces/${encodeURIComponent(provinceCode)}/wards`, { revalidate: 3600, tags: ["catalog"], softFail: true }),

  /** Menu + banner đang trong khung giờ (mục 7.2). Lỗi thì ẩn, không hỏng trang. */
  site: () => getJson<SiteContent>("/content/site", { revalidate: 60, tags: ["content"], softFail: true }),

  /** Trang tĩnh (Điều khoản, Quy chế...), có phiên bản. */
  page: (slug: string, version?: number) =>
    getJson<ContentPage>(`/content/pages/${encodeURIComponent(slug)}${version ? `/versions/${version}` : ""}`, {
      revalidate: 300,
      tags: [`page:${slug}`],
    }),

  pageVersions: (slug: string) =>
    getJson<PageVersionSummary[]>(`/content/pages/${encodeURIComponent(slug)}/versions`, { revalidate: 300, tags: [`page:${slug}`], softFail: true }),
};

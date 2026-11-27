import "server-only";
import type { CategoryDetail, CategoryTreeNode, CursorPage, HomeFeed, ListingCard, ListingDetail, Province } from "./types";

/**
 * Gọi API từ phía server Next.js (mạng nội bộ, không qua Internet).
 * Mỗi hàm khai báo thời gian cache riêng; Next lưu kết quả và làm mới nền (ISR).
 * API lỗi/không chạy: trả null để trang vẫn render được (khối trống) thay vì sập cả trang.
 */
const API_URL = process.env.API_URL ?? "http://localhost:5080";

type FetchOptions = { revalidate: number | false; tags?: string[] };

async function getJson<T>(path: string, { revalidate, tags }: FetchOptions): Promise<T | null> {
  try {
    const res = await fetch(`${API_URL}/api/v1${path}`, {
      headers: { Accept: "application/json" },
      next: { revalidate, tags },
      signal: AbortSignal.timeout(8000),
    });
    if (res.status === 404) return null;
    if (!res.ok) {
      console.error(`API ${path} -> ${res.status}`);
      return null;
    }
    return (await res.json()) as T;
  } catch (error) {
    console.error(`API ${path} failed`, error);
    return null;
  }
}

export const api = {
  // Trang chủ cache 30–60 giây (mục 5.1).
  home: () => getJson<HomeFeed>("/home", { revalidate: 60, tags: ["home"] }),

  categories: () => getJson<CategoryTreeNode[]>("/categories", { revalidate: 300, tags: ["catalog"] }),

  category: (slug: string) =>
    getJson<CategoryDetail>(`/categories/${encodeURIComponent(slug)}`, { revalidate: 300, tags: ["catalog"] }),

  provinces: () => getJson<Province[]>("/locations/provinces", { revalidate: 3600, tags: ["catalog"] }),

  listing: (seq: number) => getJson<ListingDetail>(`/listings/${seq}`, { revalidate: 60, tags: [`listing:${seq}`] }),

  /** Danh sách có lọc: kết quả thay đổi liên tục và phụ thuộc bộ lọc nên cache ngắn. */
  search: (query: URLSearchParams) =>
    getJson<CursorPage<ListingCard>>(`/listings?${query.toString()}`, { revalidate: 30 }),
};

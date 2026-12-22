import type { MetadataRoute } from "next";
import { api } from "@/lib/api";
import { categoryPath, CONSIGN_PATH, listingPath, SITE_URL, SUPPORT_PATH } from "@/lib/site";
import type { CategoryTreeNode, ListingCard } from "@/lib/types";

// Làm mới sitemap mỗi giờ.
export const revalidate = 3600;

/** Tối đa số tin đưa vào sitemap (đi theo trang 48 tin). Vượt mốc này thì chuyển sang generateSitemaps(). */
const MAX_LISTINGS = 2000;

/** Mọi tin đang bán, mới nhất trước (trước đây chỉ lấy 48 tin: shop đăng nhiều hơn thì tin cũ rơi khỏi sitemap). */
async function activeListings(): Promise<ListingCard[]> {
  const all: ListingCard[] = [];
  let cursor: string | null = null;
  do {
    const q = new URLSearchParams({ sort: "newest", limit: "48" });
    if (cursor) q.set("cursor", cursor);
    const page = await api.search(q);
    all.push(...(page?.items ?? []));
    cursor = page?.nextCursor ?? null;
  } while (cursor && all.length < MAX_LISTINGS);
  return all;
}

/**
 * Sitemap: trang chủ, trang giới thiệu ký gửi / hỗ trợ, danh mục và các tin đang bán.
 * Khi số tin lớn (>50.000 URL/file), chuyển sang generateSitemaps() chia nhiều file theo khoảng Seq.
 */
export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const [categories, listings] = await Promise.all([api.categories(), activeListings()]);

  const categoryUrls: MetadataRoute.Sitemap = [];
  const walk = (nodes: CategoryTreeNode[], parents: string[]) => {
    for (const node of nodes) {
      const slugs = [...parents, node.slug];
      categoryUrls.push({ url: `${SITE_URL}${categoryPath(slugs)}`, changeFrequency: "hourly", priority: 0.8 });
      walk(node.children, slugs);
    }
  };
  walk(categories ?? [], []);

  return [
    { url: SITE_URL, changeFrequency: "hourly", priority: 1 },
    { url: `${SITE_URL}${CONSIGN_PATH}`, changeFrequency: "monthly", priority: 0.5 },
    { url: `${SITE_URL}${SUPPORT_PATH}`, changeFrequency: "monthly", priority: 0.3 },
    ...categoryUrls,
    ...listings.map((l) => ({
      url: `${SITE_URL}${listingPath(l)}`,
      lastModified: new Date(l.bumpedAt),
      changeFrequency: "daily" as const,
      priority: 0.6,
    })),
  ];
}

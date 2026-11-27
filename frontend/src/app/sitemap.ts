import type { MetadataRoute } from "next";
import { api } from "@/lib/api";
import { categoryPath, listingPath, SITE_URL } from "@/lib/site";
import type { CategoryTreeNode } from "@/lib/types";

// Làm mới sitemap mỗi giờ.
export const revalidate = 3600;

/**
 * Sitemap: trang chủ, danh mục và các tin mới làm mới.
 * Khi số tin lớn (>50.000 URL/file), chuyển sang generateSitemaps() chia nhiều file theo khoảng Seq.
 */
export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const [categories, latest] = await Promise.all([
    api.categories(),
    api.search(new URLSearchParams({ sort: "newest", limit: "48" })),
  ]);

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
    ...categoryUrls,
    ...(latest?.items ?? []).map((l) => ({
      url: `${SITE_URL}${listingPath(l)}`,
      lastModified: new Date(l.bumpedAt),
      changeFrequency: "daily" as const,
      priority: 0.6,
    })),
  ];
}

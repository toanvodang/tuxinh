import type { MetadataRoute } from "next";
import { SITE_URL } from "@/lib/site";

export default function robots(): MetadataRoute.Robots {
  return {
    rules: {
      userAgent: "*",
      allow: "/",
      // Trang cá nhân/thao tác không có giá trị SEO.
      disallow: ["/dang-nhap", "/dang-tin", "/tai-khoan", "/yeu-thich", "/thong-bao"],
    },
    sitemap: `${SITE_URL}/sitemap.xml`,
    host: SITE_URL,
  };
}

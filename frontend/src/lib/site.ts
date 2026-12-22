export const SITE_NAME = "Tủ Xinh";
export const SITE_TAGLINE = "Món xinh tìm chủ mới.";
/** Mô tả SEO + panel trang chủ (shop tự bán + nhận ký gửi). Mở sàn lại thì dùng MARKETPLACE_DESCRIPTION. */
export const SITE_DESCRIPTION =
  "Đồ si thời trang nữ chọn lọc: ảnh thật, ghi rõ size, số đo và tình trạng. Có đồ không mặc nữa? Gửi Tủ Xinh bán giúp bạn.";
export const MARKETPLACE_DESCRIPTION =
  "Chợ pass đồ thời trang nữ: đăng tin và làm mới tin miễn phí, tìm theo size, số đo và khu vực gần bạn.";

/** Trang chính sách ký gửi (trang CMS, slug chinh-sach-ky-gui). */
export const CONSIGN_PATH = "/chinh-sach-ky-gui";
/** Trang hỗ trợ (trang CMS, slug ho-tro). */
export const SUPPORT_PATH = "/ho-tro";

export const SITE_URL = (process.env.NEXT_PUBLIC_SITE_URL || "http://localhost:3000").replace(/\/$/, "");

/** Tiêu đề trang chủ (thẻ <title>): có từ khoá khách hay tìm, khẩu hiệu vẫn nằm ở H1 và ảnh chia sẻ. */
export const SITE_TITLE = `${SITE_NAME} – Đồ si nữ chọn lọc, nhận ký gửi`;

/** Ảnh chia sẻ mặc định (public/og.png, 1200×630) cho trang không có ảnh riêng; logo vuông cho dữ liệu cấu trúc. */
export const OG_IMAGE = { url: "/og.png", width: 1200, height: 630, alt: `${SITE_NAME} – ${SITE_TAGLINE}` };
export const LOGO_PATH = "/logo.png";

/**
 * Open Graph của một trang. Next gộp metadata NÔNG: trang khai báo openGraph thì thay hẳn openGraph của layout,
 * trang không khai báo thì dùng nguyên của layout (sai tiêu đề/URL khi chia sẻ). Mọi trang index được đều gọi hàm này.
 */
export function pageOpenGraph(o: { title: string; description?: string; path: string; images?: { url: string; width?: number; height?: number; alt?: string }[] }) {
  return {
    type: "website" as const,
    locale: "vi_VN",
    siteName: SITE_NAME,
    title: o.title,
    description: o.description,
    url: o.path,
    images: o.images?.length ? o.images : [OG_IMAGE],
  };
}

/** URL tin thống nhất (dùng cho SEO, chia sẻ, và deep link app mobile sau này — mục 10). */
export function listingPath(listing: { slug: string; seq: number }): string {
  return `/tin/${listing.slug}-${listing.seq}`;
}

/** "/tin/dam-den-du-tiec-12" → 12 */
export function parseListingSeq(slugWithSeq: string): number | null {
  const match = /-(\d{1,15})$/.exec(slugWithSeq) ?? /^(\d{1,15})$/.exec(slugWithSeq);
  if (!match) return null;
  const seq = Number(match[1]);
  return Number.isSafeInteger(seq) && seq > 0 ? seq : null;
}

export function categoryPath(slugs: string[]): string {
  return `/c/${slugs.join("/")}`;
}

/** Link chia sẻ có UTM để đo lượt truy cập người bán mang về từ Facebook/Zalo (mục 8). */
export function withUtm(url: string, source: "facebook" | "zalo" | "copy"): string {
  const u = new URL(url);
  u.searchParams.set("utm_source", source);
  u.searchParams.set("utm_medium", "social");
  u.searchParams.set("utm_campaign", "seller_share");
  return u.toString();
}

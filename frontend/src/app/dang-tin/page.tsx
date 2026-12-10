import type { Metadata } from "next";
import { ListingEditor } from "@/components/sell/ListingEditor";
import { api } from "@/lib/api";

export const metadata: Metadata = { title: "Đăng tin", robots: { index: false, follow: false } };

/** Đăng tin mới (/dang-tin) hoặc sửa tin (/dang-tin?sua=123). Form chạy ở trình duyệt; server chỉ đưa danh mục + tỉnh/thành. */
export default async function SellPage({ searchParams }: PageProps<"/dang-tin">) {
  const raw = (await searchParams).sua;
  const seq = Number(Array.isArray(raw) ? raw[0] : raw);
  const [tree, provinces, site] = await Promise.all([api.categories(), api.provinces(), api.site()]);
  return (
    <div className="container">
      <ListingEditor postingOpen={site?.postingOpen ?? false} tree={tree ?? []} provinces={provinces ?? []} editSeq={Number.isSafeInteger(seq) && seq > 0 ? seq : null} />
    </div>
  );
}

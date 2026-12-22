import type { Metadata } from "next";
import { notFound, permanentRedirect } from "next/navigation";
import { ListingBrowser } from "@/components/ListingBrowser";
import { api } from "@/lib/api";
import { hasFilters } from "@/lib/listingQuery";
import { categoryPath, pageOpenGraph } from "@/lib/site";

async function load(slugs: string[]) {
  const last = slugs.at(-1);
  if (!last || slugs.length > 3) return null;
  const category = await api.category(last);
  if (!category) return null;
  return { category, canonical: categoryPath(category.breadcrumb.map((c) => c.slug)) };
}

export async function generateMetadata({ params, searchParams }: PageProps<"/c/[...slug]">): Promise<Metadata> {
  const { slug } = await params;
  const [data, site] = await Promise.all([load(slug), api.site()]);
  if (!data) return {};
  const name = data.category.category.name;
  const filtered = hasFilters(await searchParams);
  // Chế độ chỉ shop (mặc định khi chưa đọc được cấu hình): shop đồ si tự bán, không còn "đăng tin miễn phí".
  const shopMode = !(site?.postingOpen ?? false);
  const title = shopMode ? `${name} si chọn lọc, giá tốt` : `${name} cũ, pass giá tốt`;
  const description = shopMode
    ? `${name} si chọn lọc tại Tủ Xinh: ảnh thật, ghi rõ size, số đo và tình trạng từng món. Hỏi hàng nhanh qua Zalo.`
    : `Tin pass ${name.toLowerCase()} đã qua sử dụng: lọc theo size, số đo, khu vực gần bạn. Đăng tin miễn phí.`;
  return {
    title,
    description,
    // Trang có bộ lọc: không cho index, canonical về trang danh mục gốc (mục 3.2).
    alternates: { canonical: data.canonical },
    robots: filtered ? { index: false, follow: true } : undefined,
    openGraph: pageOpenGraph({ title, description, path: data.canonical }), // ảnh chia sẻ mặc định của web
  };
}

export default async function CategoryPage({ params, searchParams }: PageProps<"/c/[...slug]">) {
  const { slug } = await params;
  const data = await load(slug);
  if (!data) notFound();

  // URL sai cấp cha (vd /c/ao/dam-du-tiec) → chuyển về URL chuẩn, giữ nguyên bộ lọc.
  const current = categoryPath(slug);
  const sp = await searchParams;
  if (current !== data.canonical) {
    const qs = new URLSearchParams();
    for (const [k, v] of Object.entries(sp)) for (const x of Array.isArray(v) ? v : v ? [v] : []) qs.append(k, x);
    permanentRedirect(`${data.canonical}${qs.size ? `?${qs}` : ""}`);
  }

  return <ListingBrowser title={data.category.category.name} basePath={data.canonical} params={sp} category={data.category} />;
}

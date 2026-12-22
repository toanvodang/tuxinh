import type { Metadata } from "next";
import Link from "next/link";
import { notFound } from "next/navigation";
import { ConsignGuide, type ZaloGuideKind } from "@/components/ConsignGuide";
import { RichText } from "@/components/RichText";
import { api } from "@/lib/api";
import { formatDate } from "@/lib/format";
import { CONSIGN_PATH, pageOpenGraph, SUPPORT_PATH } from "@/lib/site";
import { stripTitle } from "@/lib/text";

// Trang thuộc mốc sau: đặt sẵn để link trong giao diện không bị 404; không cho index.
const PLACEHOLDERS: Record<string, { title: string; note: string }> = {
  "yeu-thich": { title: "Tin đã lưu", note: "Lưu tin yêu thích, theo dõi người bán — mốc 6." },
  "thong-bao": { title: "Thông báo", note: "Chuông thông báo và email gộp theo ngày — mốc 6." },
};

// Trang tĩnh do biên tập quản lý (mục 7.2): Điều khoản, Quy chế, Chính sách bảo mật, Hỗ trợ, trang thêm mới. ISR 5 phút.
export const revalidate = 300;

// Không dựng sẵn lúc build (CI không có API → trang bị dựng thành "không tìm thấy", lần dựng lại đầu tiên vẫn mang
// tiêu đề mặc định). Mỗi trang được tạo theo yêu cầu bằng dữ liệu thật rồi cache, giống /tin và /shop.
export async function generateStaticParams() {
  return [];
}

export async function generateMetadata({ params }: PageProps<"/[page]">): Promise<Metadata> {
  const slug = (await params).page;
  if (PLACEHOLDERS[slug]) return { title: PLACEHOLDERS[slug].title, robots: { index: false, follow: true } };
  const page = await api.page(slug);
  if (!page) return {};
  // Mô tả: đoạn đầu nội dung trang (bỏ ký hiệu định dạng), để Google không phải tự cắt chữ bất kỳ.
  const description = stripTitle(page.body, page.title).replace(/[#*_>`|]/g, "").replace(/\[([^\]]*)\]\([^)]*\)/g, "$1").replace(/\s+/g, " ").trim().slice(0, 160) || undefined;
  return {
    title: page.title,
    description,
    alternates: { canonical: `/${slug}` },
    openGraph: pageOpenGraph({ title: page.title, description, path: `/${slug}` }),
  };
}

export default async function StaticPage({ params }: PageProps<"/[page]">) {
  const slug = (await params).page;
  const placeholder = PLACEHOLDERS[slug];
  if (placeholder) {
    return (
      <div className="container prose">
        <h1>{placeholder.title}</h1>
        <p className="muted">Tính năng đang được xây dựng. {placeholder.note}</p>
        <Link href="/" className="btn btn-outline">
          Về trang chủ
        </Link>
      </div>
    );
  }

  const page = await api.page(slug);
  if (!page) notFound();
  // Trang ký gửi, trang hỗ trợ: nút Zalo của shop ở đầu trang (nội dung CMS chỉ là chữ, không gắn được nút).
  const zaloKind: ZaloGuideKind | null =
    `/${slug}` === CONSIGN_PATH ? "consign" : `/${slug}` === SUPPORT_PATH ? "support" : null;
  const zaloUrl = zaloKind ? ((await api.site())?.shopZaloUrl ?? null) : null;

  return (
    <article className="container prose page-body">
      <h1>{page.title}</h1>
      <p className="muted small">
        {page.legalDocument ? `Phiên bản ${page.version} · ` : ""}Cập nhật {formatDate(page.publishedAt)}
      </p>
      {zaloKind && <ConsignGuide zaloUrl={zaloUrl} kind={zaloKind} />}
      <RichText text={stripTitle(page.body, page.title)} />
    </article>
  );
}

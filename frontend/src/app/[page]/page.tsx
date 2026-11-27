import type { Metadata } from "next";
import Link from "next/link";
import { notFound } from "next/navigation";

// Các trang thuộc mốc sau. Đặt sẵn để link trong giao diện không bị 404; không cho index.
const PAGES: Record<string, { title: string; note: string }> = {
  "dang-nhap": { title: "Đăng nhập", note: "Đăng nhập bằng email, Facebook, Zalo — mốc 3." },
  "dang-tin": { title: "Đăng tin", note: "Đăng tin từng bước, chụp ảnh từ camera, tự lưu nháp — mốc 4." },
  "yeu-thich": { title: "Tin đã lưu", note: "Lưu tin yêu thích, theo dõi người bán — mốc 6." },
  "thong-bao": { title: "Thông báo", note: "Chuông thông báo và email gộp theo ngày — mốc 6." },
  "tai-khoan": { title: "Tài khoản", note: "Hồ sơ, cài đặt, phiên đăng nhập — mốc 3." },
  "dieu-khoan": { title: "Điều khoản sử dụng", note: "Nội dung do luật sư soạn, có quản lý phiên bản — mốc 5." },
  "quy-che": { title: "Quy chế hoạt động", note: "Nội dung do luật sư soạn, có quản lý phiên bản — mốc 5." },
  "chinh-sach-bao-mat": { title: "Chính sách bảo mật", note: "Nội dung do luật sư soạn, có quản lý phiên bản — mốc 5." },
  "ho-tro": { title: "Hỗ trợ", note: "Trang hỗ trợ người dùng." },
};

export const dynamicParams = false;

export function generateStaticParams() {
  return Object.keys(PAGES).map((page) => ({ page }));
}

export async function generateMetadata({ params }: PageProps<"/[page]">): Promise<Metadata> {
  const info = PAGES[(await params).page];
  return { title: info?.title, robots: { index: false, follow: true } };
}

export default async function PlaceholderPage({ params }: PageProps<"/[page]">) {
  const info = PAGES[(await params).page];
  if (!info) notFound();
  return (
    <div className="container prose">
      <h1>{info.title}</h1>
      <p className="muted">Tính năng đang được xây dựng. {info.note}</p>
      <Link href="/" className="btn btn-outline">
        Về trang chủ
      </Link>
    </div>
  );
}

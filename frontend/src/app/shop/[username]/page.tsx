import type { Metadata } from "next";
import Link from "next/link";

// Trang người bán /shop/{username} (mục 6.3): thông tin công khai + danh sách tin — mốc 3.
export const metadata: Metadata = { title: "Trang người bán", robots: { index: false, follow: true } };

export default async function ShopPage({ params }: PageProps<"/shop/[username]">) {
  const { username } = await params;
  return (
    <div className="container prose">
      <h1>Tủ đồ của @{username}</h1>
      <p className="muted">Trang người bán đang được xây dựng (mốc 3).</p>
      <Link href="/" className="btn btn-outline">
        Về trang chủ
      </Link>
    </div>
  );
}

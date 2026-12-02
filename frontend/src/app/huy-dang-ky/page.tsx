import type { Metadata } from "next";
import { Unsubscribe } from "@/components/engagement/Unsubscribe";

export const metadata: Metadata = { title: "Hủy nhận email", robots: { index: false, follow: false }, referrer: "no-referrer" };

export default async function UnsubscribePage({ searchParams }: PageProps<"/huy-dang-ky">) {
  const raw = (await searchParams).t;
  const token = (Array.isArray(raw) ? raw[0] : raw) ?? "";
  return (
    <div className="container">
      <div className="account-layout">
        <h1>Hủy nhận email thông báo</h1>
        <Unsubscribe token={token.slice(0, 500)} />
      </div>
    </div>
  );
}

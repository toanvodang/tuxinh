import type { Metadata } from "next";
import { AccountPage } from "@/components/account/AccountPage";
import { api } from "@/lib/api";

export const metadata: Metadata = { title: "Tài khoản", robots: { index: false, follow: false } };

const first = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v) ?? null;

/** Trang tài khoản (mục 6.2, 6.8): dữ liệu cá nhân tải từ trình duyệt, không render/cache ở server. */
export default async function Page({ searchParams }: PageProps<"/tai-khoan">) {
  const sp = await searchParams;
  const provinces = (await api.provinces()) ?? [];
  return (
    <div className="container">
      <AccountPage
        provinces={provinces}
        notice={{ welcome: first(sp.welcome) === "1", linked: first(sp.linked), error: first(sp.error) }}
      />
    </div>
  );
}

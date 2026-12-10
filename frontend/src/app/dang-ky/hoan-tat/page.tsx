import type { Metadata } from "next";
import { CompleteSignupForm } from "@/components/account/AuthForms";
import { api } from "@/lib/api";

export const metadata: Metadata = { title: "Hoàn tất đăng ký", robots: { index: false, follow: false } };

const first = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v) ?? "";

export default async function CompleteSignupPage({ searchParams }: PageProps<"/dang-ky/hoan-tat">) {
  const sp = await searchParams;
  const postingOpen = (await api.site())?.postingOpen ?? false;
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Hoàn tất đăng ký</h1>
        <div className="auth-card">
          <CompleteSignupForm ticket={first(sp.ticket)} next={first(sp.next) || "/"} postingOpen={postingOpen} />
        </div>
      </div>
    </div>
  );
}

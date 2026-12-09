import type { Metadata } from "next";
import { LoginForm } from "@/components/account/AuthForms";
import { reasonText } from "@/lib/loginReason";

export const metadata: Metadata = { title: "Đăng nhập", robots: { index: false, follow: false } };

const first = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v) ?? null;

export default async function LoginPage({ searchParams }: PageProps<"/dang-nhap">) {
  const sp = await searchParams;
  const reason = first(sp["ly-do"]);
  const text = reasonText("login", reason);
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Đăng nhập</h1>
        {text ? (
          <p className="auth-reason" role="status">
            {text}
          </p>
        ) : (
          <p className="muted">Đăng tin, lưu tin yêu thích và quản lý tủ đồ của bạn.</p>
        )}
        <div className="auth-card">
          <LoginForm next={first(sp.next) ?? "/"} error={first(sp.error)} reason={reason} />
        </div>
      </div>
    </div>
  );
}

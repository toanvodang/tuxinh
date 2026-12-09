import type { Metadata } from "next";
import { RegisterForm } from "@/components/account/AuthForms";
import { reasonText } from "@/lib/loginReason";

export const metadata: Metadata = { title: "Tạo tài khoản", robots: { index: false, follow: false } };

const first = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v) ?? null;

export default async function RegisterPage({ searchParams }: PageProps<"/dang-ky">) {
  const sp = await searchParams;
  const reason = first(sp["ly-do"]);
  const text = reasonText("register", reason);
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Tạo tài khoản</h1>
        {text ? (
          <p className="auth-reason" role="status">
            {text}
          </p>
        ) : (
          <p className="muted">Miễn phí. Đăng tin pass đồ trong vài phút.</p>
        )}
        <div className="auth-card">
          <RegisterForm next={first(sp.next) ?? "/"} reason={reason} />
        </div>
      </div>
    </div>
  );
}

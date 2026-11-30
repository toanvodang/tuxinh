import type { Metadata } from "next";
import { RegisterForm } from "@/components/account/AuthForms";

export const metadata: Metadata = { title: "Tạo tài khoản", robots: { index: false, follow: false } };

export default async function RegisterPage({ searchParams }: PageProps<"/dang-ky">) {
  const next = (await searchParams).next;
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Tạo tài khoản</h1>
        <p className="muted">Miễn phí. Đăng tin pass đồ trong vài phút.</p>
        <div className="auth-card">
          <RegisterForm next={(Array.isArray(next) ? next[0] : next) ?? "/"} />
        </div>
      </div>
    </div>
  );
}

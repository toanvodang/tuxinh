import type { Metadata } from "next";
import { RegisterForm } from "@/components/account/AuthForms";
import { api } from "@/lib/api";
import { reasonText } from "@/lib/loginReason";

export const metadata: Metadata = { title: "Tạo tài khoản", robots: { index: false, follow: false } };

const first = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v) ?? null;

export default async function RegisterPage({ searchParams }: PageProps<"/dang-ky">) {
  const sp = await searchParams;
  const reason = first(sp["ly-do"]);
  const text = reasonText("register", reason);
  const postingOpen = (await api.site())?.postingOpen ?? false;
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Tạo tài khoản</h1>
        {text ? (
          <p className="auth-reason" role="status">
            {text}
          </p>
        ) : (
          <p className="muted">
            {postingOpen ? "Miễn phí. Đăng tin pass đồ trong vài phút." : "Miễn phí. Lưu món yêu thích và nhận thông báo khi shop có đồ mới."}
          </p>
        )}
        <div className="auth-card">
          <RegisterForm next={first(sp.next) ?? "/"} reason={reason} postingOpen={postingOpen} />
        </div>
      </div>
    </div>
  );
}

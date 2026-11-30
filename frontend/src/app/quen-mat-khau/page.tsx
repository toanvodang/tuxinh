import type { Metadata } from "next";
import { ForgotPasswordForm } from "@/components/account/AuthForms";

export const metadata: Metadata = { title: "Quên mật khẩu", robots: { index: false, follow: false } };

export default function ForgotPasswordPage() {
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Quên mật khẩu</h1>
        <p className="muted">Nhập email đã đăng ký, chúng tôi sẽ gửi link đặt mật khẩu mới.</p>
        <div className="auth-card">
          <ForgotPasswordForm />
        </div>
      </div>
    </div>
  );
}

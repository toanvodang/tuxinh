import type { Metadata } from "next";
import Link from "next/link";
import { ResetPasswordForm } from "@/components/account/AuthForms";

export const metadata: Metadata = { title: "Đặt mật khẩu mới", robots: { index: false, follow: false } };

export default async function ResetPasswordPage({ searchParams }: PageProps<"/dat-lai-mat-khau">) {
  const raw = (await searchParams).token;
  const token = (Array.isArray(raw) ? raw[0] : raw) ?? "";
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Đặt mật khẩu mới</h1>
        <div className="auth-card">
          {token ? (
            <ResetPasswordForm token={token} />
          ) : (
            <p>
              Link không hợp lệ. <Link href="/quen-mat-khau">Yêu cầu link mới</Link>
            </p>
          )}
        </div>
      </div>
    </div>
  );
}

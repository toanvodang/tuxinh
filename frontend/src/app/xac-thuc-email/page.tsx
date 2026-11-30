import type { Metadata } from "next";
import { VerifyEmail } from "@/components/account/AuthForms";

// Token nằm trong URL: không cho index, không gửi Referrer (đã đặt Referrer-Policy toàn site).
export const metadata: Metadata = { title: "Xác thực email", robots: { index: false, follow: false } };

export default async function VerifyEmailPage({ searchParams }: PageProps<"/xac-thuc-email">) {
  const token = (await searchParams).token;
  return (
    <div className="container">
      <div className="auth-wrap">
        <h1>Xác thực email</h1>
        <div className="auth-card">
          <VerifyEmail token={(Array.isArray(token) ? token[0] : token) ?? ""} />
        </div>
      </div>
    </div>
  );
}

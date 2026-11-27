import Link from "next/link";
import { HangerIcon } from "@/components/Icons";

export default function NotFound() {
  return (
    <div className="container prose" style={{ textAlign: "center" }}>
      <div style={{ color: "var(--brand)", display: "flex", justifyContent: "center" }}>
        <HangerIcon size={72} strokeWidth={1.4} />
      </div>
      <h1>Không tìm thấy trang</h1>
      <p className="muted">Tin có thể đã bị gỡ hoặc đường dẫn không đúng.</p>
      <div className="center">
        <Link href="/" className="btn btn-primary">
          Về trang chủ
        </Link>
      </div>
    </div>
  );
}

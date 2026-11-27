"use client";

import Link from "next/link";

// Lỗi bất ngờ khi render: không lộ chi tiết kỹ thuật cho người dùng (chi tiết đã ghi ở log server).
export default function Error({ reset }: { error: Error & { digest?: string }; reset: () => void }) {
  return (
    <div className="container prose" style={{ textAlign: "center" }}>
      <h1>Có lỗi xảy ra</h1>
      <p className="muted">Bạn thử tải lại trang sau ít giây nhé.</p>
      <div className="center" style={{ gap: 12 }}>
        <button type="button" className="btn btn-primary" onClick={reset}>
          Thử lại
        </button>
        <Link href="/" className="btn btn-outline">
          Về trang chủ
        </Link>
      </div>
    </div>
  );
}

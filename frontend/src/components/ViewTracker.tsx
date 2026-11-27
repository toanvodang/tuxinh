"use client";

import { useEffect } from "react";

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5080";

/**
 * Ghi 1 lượt xem sau khi người dùng ở lại trang ~1,5 giây (bỏ qua bot lướt nhanh / bấm nhầm).
 * API tự chống đếm trùng theo khách trong 6 giờ. Trang vẫn cache được vì lượt xem gửi từ trình duyệt.
 */
export function ViewTracker({ seq }: { seq: number }) {
  useEffect(() => {
    const timer = setTimeout(() => {
      fetch(`${API_URL}/api/v1/listings/${seq}/views`, { method: "POST", keepalive: true, mode: "cors" }).catch(() => {});
    }, 1500);
    return () => clearTimeout(timer);
  }, [seq]);
  return null;
}

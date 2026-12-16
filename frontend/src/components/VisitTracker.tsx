"use client";

import { usePathname } from "next/navigation";
import { useEffect } from "react";

const API_URL = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5080";

/** Không hoạt động quá 30 phút thì lần quay lại tính là lượt truy cập mới (giống cách GA tính phiên). */
const IDLE_MS = 30 * 60_000;
const LAST_KEY = "tx_visit_last";
const DAY_KEY = "tx_visit_day";
/** Trình duyệt đã từng mở trang quản trị: không đếm nữa, để số liệu không lẫn lượt vào của chính người quản lý web. */
const STAFF_KEY = "tx_visit_staff";

/** Ngày theo giờ VN (yyyy-MM-dd). */
function vnDay(t: number): string {
  return new Date(t + 7 * 3600_000).toISOString().slice(0, 10);
}

function check(pathname: string) {
  try {
    if (pathname.startsWith("/quan-tri")) {
      localStorage.setItem(STAFF_KEY, "1");
      return;
    }
    if (localStorage.getItem(STAFF_KEY)) return;

    const now = Date.now();
    const last = Number(localStorage.getItem(LAST_KEY) || 0);
    localStorage.setItem(LAST_KEY, String(now));
    if (now - last < IDLE_MS) return;

    const day = vnDay(now);
    const prevDay = localStorage.getItem(DAY_KEY);
    localStorage.setItem(DAY_KEY, day);
    fetch(`${API_URL}/api/v1/events/visit`, {
      method: "POST",
      mode: "cors",
      keepalive: true,
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ firstToday: prevDay !== day, firstEver: prevDay === null }),
    }).catch(() => {});
  } catch {
    // Trình duyệt chặn localStorage: bỏ qua, không đếm (tránh đếm mỗi trang là 1 lượt).
  }
}

/**
 * Đếm lượt truy cập theo giờ cho trang Thống kê (khách vào web lúc nào). Trang được cache nên phải báo từ trình duyệt.
 * Chỉ lưu trong localStorage thời điểm hoạt động cuối + ngày vào gần nhất; API chỉ cộng số, không biết ai vào, không cookie.
 */
export function VisitTracker() {
  const pathname = usePathname();

  useEffect(() => {
    check(pathname);
  }, [pathname]);

  useEffect(() => {
    // Để tab mở rồi quay lại sau ≥ 30 phút cũng là 1 lượt truy cập mới.
    const onVisibility = () => {
      if (document.visibilityState === "visible") check(location.pathname);
      else {
        try {
          localStorage.setItem(LAST_KEY, String(Date.now()));
        } catch {}
      }
    };
    document.addEventListener("visibilitychange", onVisibility);
    return () => document.removeEventListener("visibilitychange", onVisibility);
  }, []);

  return null;
}

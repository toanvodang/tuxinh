"use client";

import { useEffect } from "react";
import { track } from "@/lib/analytics";

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5080";

/**
 * Ghi 1 lượt tìm kiếm (mục 7.5, 8) khi trang kết quả hiện ra: đếm cho dashboard quản trị (top từ khoá, từ khoá không ra kết quả)
 * và gửi sự kiện "search" cho GA4 nếu người dùng đã đồng ý. Trang kết quả được cache nên phải gửi từ trình duyệt.
 * Không kèm cookie: API chỉ đếm, không biết ai tìm.
 */
export function SearchTracker({ q, hasResults, filtered }: { q: string; hasResults: boolean; filtered: boolean }) {
  useEffect(() => {
    const term = q.trim();
    if (term.length < 2) return;
    const timer = setTimeout(() => {
      fetch(`${API_URL}/api/v1/events/search`, {
        method: "POST",
        mode: "cors",
        keepalive: true,
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ q: term, hasResults, filtered }),
      }).catch(() => {});
      track({ name: "search", term, results: hasResults });
    }, 800);
    return () => clearTimeout(timer);
  }, [q, hasResults, filtered]);
  return null;
}

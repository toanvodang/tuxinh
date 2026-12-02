"use client";

import Link from "next/link";
import { useEffect } from "react";
import { refreshUnread, useEngagement } from "@/lib/engagement";
import { BellIcon } from "./Icons";

/**
 * Chuông thông báo (mục 6.5) — chỉ hiện khi đã đăng nhập (khách thì chuông luôn trống).
 * Số chưa đọc hỏi lại khi người dùng quay lại tab, tối đa 1 lần/phút; không giữ kết nối thường trực.
 */
export function NotificationBell() {
  const { status, unread } = useEngagement();

  useEffect(() => {
    const onVisible = () => {
      if (document.visibilityState === "visible") refreshUnread();
    };
    document.addEventListener("visibilitychange", onVisible);
    return () => document.removeEventListener("visibilitychange", onVisible);
  }, []);

  if (status !== "user") return null;
  const label = unread > 0 ? `Thông báo (${unread} chưa đọc)` : "Thông báo";
  return (
    <Link href="/thong-bao" className="icon-btn" aria-label={label} title={label}>
      <BellIcon />
      {unread > 0 && <span className="count-badge">{unread > 99 ? "99+" : unread}</span>}
    </Link>
  );
}

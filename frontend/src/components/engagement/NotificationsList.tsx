"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { ApiError, apiFetch } from "@/lib/client";
import { setUnread, useEngagement } from "@/lib/engagement";
import { timeAgo } from "@/lib/format";
import type { AppNotification, NotificationsPage } from "@/lib/types";
import { loginUrl } from "@/lib/loginReason";

/** /thong-bao: thông báo trên web (mục 6.5). Bấm một thông báo = đã đọc; có nút đánh dấu tất cả. */
export function NotificationsList() {
  const router = useRouter();
  const { status } = useEngagement();
  const [items, setItems] = useState<AppNotification[] | null>(null);
  const [next, setNext] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (status === "guest") router.replace(loginUrl("/thong-bao", "thong-bao"));
  }, [status, router]);

  const fetchPage = (before: number | null) =>
    apiFetch<NotificationsPage>(`/me/notifications${before ? `?before=${before}` : ""}`).then((page) => {
      setItems((prev) => (before && prev ? [...prev, ...page.items] : page.items));
      setNext(page.nextBefore);
      setUnread(page.unread);
    });
  const fail = (e: unknown) => setError(e instanceof ApiError ? e.problem.title : "Không tải được thông báo, vui lòng thử lại.");

  const older = async () => {
    if (!next) return;
    setBusy(true);
    setError(null);
    await fetchPage(next).catch(fail);
    setBusy(false);
  };

  useEffect(() => {
    if (status === "user") fetchPage(null).catch(fail);
  }, [status]);

  const markRead = async (body: { ids: number[] } | { upToId: number }) => {
    try {
      const res = await apiFetch<{ unread: number }>("/me/notifications/read", { method: "POST", body });
      setUnread(res.unread);
      const ids = "ids" in body ? new Set(body.ids) : null;
      setItems((list) => list?.map((n) => (ids ? ids.has(n.id) : n.id <= (body as { upToId: number }).upToId) ? { ...n, isRead: true } : n) ?? null);
    } catch {
      // đánh dấu đã đọc lỗi không chặn việc mở thông báo
    }
  };

  if (status !== "user" || (!items && !error)) return <p className="muted" style={{ margin: "48px 0" }}>Đang tải…</p>;

  const hasUnread = items?.some((n) => !n.isRead);
  return (
    <>
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 12, flexWrap: "wrap" }}>
        <h1>Thông báo</h1>
        {hasUnread && items && (
          <button type="button" className="btn btn-outline" onClick={() => markRead({ upToId: items[0].id })}>
            Đánh dấu tất cả đã đọc
          </button>
        )}
      </div>
      {error && <p className="form-message">{error}</p>}
      {items && items.length === 0 && (
        <p className="muted">
          Chưa có thông báo nào. Bạn sẽ được báo khi shop đang theo dõi đăng tin mới, tin đã lưu giảm giá hoặc đã bán, và khi tin của bạn được duyệt.
        </p>
      )}
      {items && items.length > 0 && (
        <ul className="notif-list">
          {items.map((n) => {
            const content = (
              <>
                <p className="title">{n.title}</p>
                <p className="body">{n.body}</p>
                <time dateTime={n.createdAt}>{timeAgo(n.createdAt)}</time>
              </>
            );
            const cls = `notif-item${n.isRead ? "" : " is-unread"}`;
            return (
              <li key={n.id}>
                {n.linkPath ? (
                  <Link href={n.linkPath} className={cls} onClick={() => !n.isRead && void markRead({ ids: [n.id] })}>
                    {content}
                  </Link>
                ) : (
                  <div className={cls} onClick={() => !n.isRead && void markRead({ ids: [n.id] })}>
                    {content}
                  </div>
                )}
              </li>
            );
          })}
        </ul>
      )}
      {next && (
        <div style={{ textAlign: "center", margin: "24px 0" }}>
          <button type="button" className="btn btn-outline" disabled={busy} onClick={older}>
            {busy ? "Đang tải…" : "Xem thông báo cũ hơn"}
          </button>
        </div>
      )}
      <p className="muted" style={{ marginTop: 24 }}>
        Email thông báo gộp tối đa 1 lần/ngày. Chọn loại email muốn nhận trong <Link href="/tai-khoan">Tài khoản → Cài đặt</Link>.
      </p>
    </>
  );
}

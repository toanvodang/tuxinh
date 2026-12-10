"use client";

import Link from "next/link";
import { useCanPost } from "@/components/PostLink";
import { PostingClosedNote } from "./PostingClosedNote";
import { useRouter } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { track } from "@/lib/analytics";
import { ApiError, apiFetch, loadMe, useMe } from "@/lib/client";
import { formatPrice } from "@/lib/format";
import { listingPath } from "@/lib/site";
import type { MyListingItem, MyListingsPage } from "@/lib/types";
import { loginUrl } from "@/lib/loginReason";

const TABS = [
  { id: "", label: "Tất cả" },
  { id: "active", label: "Đang hiển thị" },
  { id: "pending", label: "Chờ duyệt" },
  { id: "hidden", label: "Đã ẩn" },
  { id: "sold", label: "Đã bán" },
  { id: "expired", label: "Hết hạn" },
  { id: "rejected", label: "Bị từ chối" },
] as const;

const STATUS_LABELS: Record<MyListingItem["status"], string> = {
  Active: "Đang hiển thị",
  Pending: "Chờ duyệt",
  Hidden: "Đã ẩn",
  Sold: "Đã bán",
  Expired: "Hết hạn",
  Rejected: "Bị từ chối",
  Removed: "Bị gỡ",
  Suspended: "Tạm ẩn chờ kiểm tra",
};

/** Quản lý tin (mục 4.3, 4.4): làm mới, đã bán, ẩn/hiện, còn hàng, sửa, xoá; số liệu xem / lưu / liên hệ từng tin. */
export function MyListings({ submittedSeq, postingOpen }: { submittedSeq: number | null; postingOpen: boolean }) {
  const router = useRouter();
  const { status: auth } = useMe();
  const canPost = useCanPost(postingOpen);
  // ?tab=hidden từ link trong email thông báo.
  const [tab, setTab] = useState<string>(() =>
    typeof window === "undefined" ? "" : (TABS.find((t) => t.id === new URLSearchParams(window.location.search).get("tab"))?.id ?? ""),
  );
  const [page, setPage] = useState<MyListingsPage | null>(null);
  const [busy, setBusy] = useState<number | null>(null);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(
    submittedSeq ? { text: "Đã gửi tin. Tin sẽ hiển thị sau khi được duyệt.", ok: true } : null,
  );
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    loadMe(true);
  }, []);
  useEffect(() => {
    if (auth === "guest") router.replace(loginUrl("/tin-cua-toi", "tin-cua-toi"));
  }, [auth, router]);

  const load = useCallback(
    (status: string) =>
      apiFetch<MyListingsPage>(`/my/listings${status ? `?status=${status}` : ""}`).then((data) => {
        setPage(data);
        setNow(Date.now());
      }),
    [],
  );

  useEffect(() => {
    if (auth !== "user") return;
    let cancelled = false;
    apiFetch<MyListingsPage>(`/my/listings${tab ? `?status=${tab}` : ""}`)
      .then((data) => {
        if (cancelled) return;
        setPage(data);
        setNow(Date.now());
      })
      .catch(() => {
        if (!cancelled) setMessage({ text: "Không tải được danh sách tin, vui lòng tải lại trang.", ok: false });
      });
    return () => {
      cancelled = true;
    };
  }, [auth, tab]);

  // Đếm ngược "làm mới sau …" cập nhật mỗi phút.
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 60_000);
    return () => clearInterval(timer);
  }, []);

  const act = async (item: MyListingItem, action: "bump" | "sold" | "hide" | "show" | "renew" | "delete", confirmText?: string) => {
    if (confirmText && !window.confirm(confirmText)) return;
    setBusy(item.seq);
    setMessage(null);
    try {
      await apiFetch(`/my/listings/${item.seq}${action === "delete" ? "" : `/${action}`}`, { method: action === "delete" ? "DELETE" : "POST" });
      if (action === "bump") track({ name: "bump_listing", seq: item.seq });
      const done: Record<typeof action, string> = {
        bump: "Đã làm mới — tin lên đầu danh sách.",
        sold: "Đã đánh dấu đã bán.",
        hide: "Đã ẩn tin.",
        show: "Tin đã hiển thị lại.",
        renew: "Đã gia hạn tin thêm một kỳ.",
        delete: "Đã xoá tin.",
      };
      setMessage({ text: done[action], ok: true });
      await load(tab);
    } catch (e) {
      setMessage({ text: e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại.", ok: false });
    } finally {
      setBusy(null);
    }
  };

  if (!page) return <p className="muted" style={{ margin: "48px 0" }}>Đang tải…</p>;
  const q = page.quota;

  return (
    <div className="my-listings">
      <div className="account-head">
        <h1 style={{ flex: 1 }}>Tin của tôi</h1>
        {canPost && (
          <Link href="/dang-tin" className="btn btn-primary">
            Đăng tin mới
          </Link>
        )}
      </div>
      {!canPost && <PostingClosedNote compact />}
      <p className="muted">
        Hôm nay: đã đăng {q.postedToday}/{q.dailyLimit} tin · đã làm mới {q.bumpsToday}/{q.bumpDailyLimit} lượt. Mỗi tin làm mới được 1 lần /{" "}
        {q.bumpCooldownHours} giờ.
      </p>
      {message && (
        <p className={`form-message${message.ok ? " ok" : ""}`} role={message.ok ? "status" : "alert"}>
          {message.text}
        </p>
      )}

      <div className="account-tabs" role="tablist" aria-label="Lọc theo trạng thái">
        {TABS.map((t) => {
          const count = t.id ? (page.counts[t.id] ?? 0) : Object.values(page.counts).reduce((a, b) => a + b, 0);
          return (
            <button key={t.id} type="button" role="tab" className="btn btn-outline" aria-selected={tab === t.id} onClick={() => setTab(t.id)}>
              {t.label} ({count})
            </button>
          );
        })}
      </div>

      {page.items.length === 0 ? (
        <p className="muted" style={{ margin: "32px 0" }}>
          Chưa có tin nào ở mục này.{canPost && <> <Link href="/dang-tin">Đăng tin đầu tiên</Link></>}
        </p>
      ) : (
        <ul className="my-list">
          {page.items.map((item) => {
            const bumpWait = item.nextBumpAt ? new Date(item.nextBumpAt).getTime() - now : 0;
            const public_ = ["Active", "Sold", "Expired"].includes(item.status);
            return (
              <li key={item.seq} className="my-item">
                <div className="my-thumb">
                  {/* eslint-disable-next-line @next/next/no-img-element -- ảnh đã resize sẵn 300px */}
                  {item.coverUrl ? <img src={item.coverUrl} alt="" loading="lazy" /> : null}
                </div>
                <div className="my-body">
                  {public_ ? (
                    <Link href={listingPath(item)} className="my-title">
                      {item.title}
                    </Link>
                  ) : (
                    <span className="my-title">{item.title}</span>
                  )}
                  <p className="my-meta">
                    <strong>{formatPrice(item.price)}</strong>
                    {item.isNegotiable ? " · thương lượng" : ""} · <span className={`status status-${item.status.toLowerCase()}`}>{STATUS_LABELS[item.status]}</span>
                  </p>
                  {item.statusReason && (item.status === "Rejected" || item.status === "Removed") && (
                    <p className="field-error">Lý do: {item.statusReason}</p>
                  )}
                  {item.status === "Suspended" && (
                    <p className="field-error">Tin đang tạm ẩn trong lúc chúng tôi kiểm tra (báo cáo vi phạm hoặc tài khoản đang bị khoá).</p>
                  )}

                  <p className="my-stats">
                    {item.views} lượt xem · {item.favorites} lượt lưu · {item.contacts} lượt liên hệ
                    {item.status === "Active" && item.expiresAt ? ` · hết hạn ${new Date(item.expiresAt).toLocaleDateString("vi-VN")}` : ""}
                  </p>
                  <div className="my-actions">
                    {canPost && item.status === "Active" && (
                      <button
                        type="button"
                        className="btn btn-primary"
                        disabled={busy === item.seq || bumpWait > 0}
                        onClick={() => void act(item, "bump")}
                        title={bumpWait > 0 ? "Mỗi tin làm mới tối đa 1 lần / 24 giờ" : undefined}
                      >
                        {bumpWait > 0 ? `Làm mới sau ${duration(bumpWait)}` : "Làm mới"}
                      </button>
                    )}
                    {canPost && item.status === "Expired" && (
                      <button type="button" className="btn btn-primary" disabled={busy === item.seq} onClick={() => void act(item, "renew")}>
                        Còn hàng
                      </button>
                    )}
                    {item.status === "Hidden" && (
                      <button type="button" className="btn btn-primary" disabled={busy === item.seq} onClick={() => void act(item, "show")}>
                        Hiện lại
                      </button>
                    )}
                    {item.status === "Active" && (
                      <button
                        type="button"
                        className="btn btn-outline"
                        disabled={busy === item.seq}
                        onClick={() => void act(item, "sold", "Đánh dấu đã bán? Tin rời khỏi danh sách nhưng trang tin vẫn giữ nhãn “Đã bán”.")}
                      >
                        Đã bán
                      </button>
                    )}
                    {item.status === "Active" && (
                      <button type="button" className="btn btn-outline" disabled={busy === item.seq} onClick={() => void act(item, "hide")}>
                        Ẩn
                      </button>
                    )}
                    {canPost && ["Active", "Pending", "Hidden", "Expired", "Rejected"].includes(item.status) && (
                      <Link href={`/dang-tin?sua=${item.seq}`} className="btn btn-outline">
                        Sửa
                      </Link>
                    )}
                    {item.status !== "Removed" && (
                      <button
                        type="button"
                        className="btn btn-ghost"
                        disabled={busy === item.seq}
                        onClick={() => void act(item, "delete", "Xoá tin này? Không khôi phục được.")}
                      >
                        Xoá
                      </button>
                    )}
                  </div>
                </div>
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}

function duration(ms: number): string {
  const minutes = Math.ceil(ms / 60_000);
  if (minutes < 60) return `${minutes} phút`;
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return rest ? `${hours} giờ ${rest} phút` : `${hours} giờ`;
}

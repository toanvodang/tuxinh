"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { adminFetch, dateTime, errorText, LISTING_STATUS_LABELS, type ReasonTemplates, type ReportGroup, type ReportItem } from "@/lib/admin";
import { Message, ReasonPicker, SellerCard } from "./shared";

/**
 * Hàng chờ báo cáo vi phạm (mục 7.4): gộp theo tin / người bán, nhiều người báo cáo nhất lên trước.
 * Xử lý xong thì mọi báo cáo đang mở của mục đó đóng lại và người báo cáo nhận email kết quả.
 */
export function ReportsAdmin() {
  const [status, setStatus] = useState<"open" | "resolved">("open");
  const [groups, setGroups] = useState<ReportGroup[] | null>(null);
  const [current, setCurrent] = useState<ReportGroup | null>(null);
  const [items, setItems] = useState<ReportItem[]>([]);
  const [reasons, setReasons] = useState<ReasonTemplates | null>(null);
  const [remove, setRemove] = useState(false);
  const [reason, setReason] = useState({ code: "", note: "" });
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    setGroups(await adminFetch<ReportGroup[]>(`/admin/reports?status=${status}`));
    setCurrent(null);
  }, [status]);

  useEffect(() => {
    adminFetch<ReportGroup[]>(`/admin/reports?status=${status}`)
      .then((g) => {
        setGroups(g);
        setCurrent(null);
      })
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, [status]);
  useEffect(() => {
    adminFetch<ReasonTemplates>("/admin/moderation/reasons").then(setReasons).catch(() => undefined);
  }, []);

  const open = async (g: ReportGroup) => {
    setCurrent(g);
    setRemove(false);
    setReason({ code: "", note: "" });
    const q = g.targetType === "listing" ? `listingSeq=${g.listingSeq}` : `sellerId=${g.seller.id}`;
    const list = await adminFetch<ReportItem[]>(`/admin/reports/items?${q}`);
    // Báo cáo người bán: chỉ hiện báo cáo trang shop (báo cáo từng tin nằm ở nhóm của tin đó).
    setItems(g.targetType === "seller" ? list.filter((i) => i.listingSeq === null) : list);
  };

  const resolve = async (outcome: "dismiss" | "uphold") => {
    if (!current) return;
    setBusy(true);
    setMessage(null);
    try {
      await adminFetch("/admin/reports/resolve", {
        method: "POST",
        body: {
          listingSeq: current.targetType === "listing" ? current.listingSeq : null,
          sellerId: current.targetType === "seller" ? current.seller.id : null,
          outcome,
          removeListing: outcome === "uphold" && remove,
          reasonCode: reason.code || null,
          note: reason.note || null,
        },
      });
      setMessage({ text: "Đã xử lý. Người báo cáo sẽ nhận email kết quả.", ok: true });
      await load();
    } catch (e) {
      setMessage({ text: errorText(e), ok: false });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="admin-page">
      <div className="admin-head">
        <h1>Báo cáo vi phạm</h1>
        <div className="account-tabs" role="tablist">
          <button type="button" role="tab" className="btn btn-outline" aria-selected={status === "open"} onClick={() => setStatus("open")}>
            Đang chờ
          </button>
          <button type="button" role="tab" className="btn btn-outline" aria-selected={status === "resolved"} onClick={() => setStatus("resolved")}>
            Đã xử lý (30 ngày)
          </button>
        </div>
      </div>
      <Message value={message} />
      {groups === null ? (
        <p className="muted">Đang tải…</p>
      ) : groups.length === 0 ? (
        <p className="empty-note">Không có báo cáo nào.</p>
      ) : (
        <div className="split">
          <ul className="split-list queue">
            {groups.map((g) => {
              const key = `${g.targetType}:${g.listingSeq ?? g.seller.id}`;
              const active = current && `${current.targetType}:${current.listingSeq ?? current.seller.id}` === key;
              return (
                <li key={key} className={active ? "current" : undefined}>
                  <button type="button" className="queue-item" onClick={() => void open(g)}>
                    {/* eslint-disable-next-line @next/next/no-img-element -- ảnh 300px */}
                    {g.coverUrl ? <img src={g.coverUrl} alt="" loading="lazy" /> : <span className="thumb-empty">{g.targetType === "seller" ? "👤" : ""}</span>}
                    <span>
                      <strong>{g.targetType === "listing" ? g.listingTitle : `Người bán: ${g.seller.displayName}`}</strong>
                      <span className="muted small">
                        {g.reporters} người báo cáo · {g.count} báo cáo · gần nhất {dateTime(g.lastAt)}
                      </span>
                      <span className="flags">
                        {g.listingStatus === "Suspended" && <span className="flag danger">Đang tạm ẩn</span>}
                        {Object.entries(g.reasons).map(([r, n]) => (
                          <span key={r} className="flag">
                            {reasons?.report.find((x) => x.code === r)?.label ?? r} × {n}
                          </span>
                        ))}
                      </span>
                    </span>
                  </button>
                </li>
              );
            })}
          </ul>
          {current && (
            <div className="split-detail form-stack">
              <h2>{current.targetType === "listing" ? current.listingTitle : `Báo cáo người bán ${current.seller.displayName}`}</h2>
              {current.targetType === "listing" && (
                <p className="muted">
                  Tin #{current.listingSeq} · {LISTING_STATUS_LABELS[current.listingStatus ?? ""] ?? current.listingStatus} ·{" "}
                  <Link href={`/quan-tri/tin-dang?seq=${current.listingSeq}`}>Xem chi tiết, lịch sử tin</Link>
                </p>
              )}
              <SellerCard seller={current.seller} />
              <ul className="report-items">
                {items.map((i) => (
                  <li key={i.id}>
                    <strong>{i.reasonLabel}</strong> — {i.reporterName} (@{i.reporterUsername}), {dateTime(i.createdAt)}
                    {i.note && <p className="quote">{i.note}</p>}
                    {i.resolution && <p className="muted small">Kết quả: {i.resolution}</p>}
                  </li>
                ))}
              </ul>
              {status === "open" && (
                <div className="admin-card form-stack">
                  <h3>Xử lý</h3>
                  {current.targetType === "listing" ? (
                    <label className="check">
                      <input type="checkbox" checked={remove} onChange={(e) => setRemove(e.target.checked)} />
                      Vi phạm: gỡ tin (người bán nhận thông báo kèm lý do)
                    </label>
                  ) : (
                    <p className="muted small">
                      Cần khoá tài khoản? Mở <Link href={`/quan-tri/nguoi-dung?id=${current.seller.id}`}>trang người dùng</Link> rồi quay lại đánh dấu
                      “Vi phạm”.
                    </p>
                  )}
                  {reasons && (
                    <ReasonPicker templates={reasons.reject} value={reason} onChange={setReason} label={remove ? "Lý do gỡ tin" : "Ghi chú kết quả"} />
                  )}
                  <div className="row-actions">
                    <button type="button" className="btn btn-primary" disabled={busy || (remove && !reason.code && !reason.note.trim())} onClick={() => void resolve("uphold")}>
                      {remove ? "Vi phạm — gỡ tin" : "Vi phạm — đã xử lý"}
                    </button>
                    <button type="button" className="btn btn-outline" disabled={busy || remove} onClick={() => void resolve("dismiss")}>
                      Không vi phạm{current.listingStatus === "Suspended" ? " — hiện lại tin" : ""}
                    </button>
                  </div>
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

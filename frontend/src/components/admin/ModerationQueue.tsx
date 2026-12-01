"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { adminFetch, dateTime, errorText, flagLabel, type DecisionResult, type ModerationItem, type ReasonTemplates } from "@/lib/admin";
import { formatPrice } from "@/lib/format";
import { ListingPreview, ReasonPicker } from "./shared";

const FLAGS = ["", "keyword", "new_account", "contact_info", "abnormal_price", "reported_account", "manual"];

/**
 * Hàng chờ duyệt (mục 7.3, 9.2): danh sách bên trái, xem trước tin bên phải; duyệt / từ chối từng tin hoặc hàng loạt,
 * lý do từ chối chọn từ mẫu. Phím tắt: J/K chuyển tin, A duyệt, R từ chối, X chọn.
 */
export function ModerationQueue() {
  const [items, setItems] = useState<ModerationItem[] | null>(null);
  const [total, setTotal] = useState(0);
  const [flag, setFlag] = useState("");
  const [current, setCurrent] = useState(0);
  const [selected, setSelected] = useState<Set<number>>(new Set());
  const [reasons, setReasons] = useState<ReasonTemplates | null>(null);
  const [rejecting, setRejecting] = useState<number[] | null>(null);
  const [reason, setReason] = useState({ code: "", note: "" });
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  const apply = useCallback((q: { items: ModerationItem[]; total: number }) => {
    setItems(q.items);
    setTotal(q.total);
    setCurrent(0);
    setSelected(new Set());
  }, []);
  const load = useCallback(async (f: string) => apply(await fetchQueue(f)), [apply]);

  useEffect(() => {
    fetchQueue(flag)
      .then(apply)
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, [flag, apply]);

  const toggle = useCallback(
    (seq: number) =>
      setSelected((s) => {
        const next = new Set(s);
        if (next.has(seq)) next.delete(seq);
        else next.add(seq);
        return next;
      }),
    [],
  );
  useEffect(() => {
    adminFetch<ReasonTemplates>("/admin/moderation/reasons").then(setReasons).catch(() => undefined);
  }, []);

  const item = items?.[current] ?? null;

  const decide = useCallback(
    async (seqs: number[], action: "approve" | "reject", code?: string, note?: string) => {
      if (seqs.length === 0) return;
      setBusy(true);
      setMessage(null);
      try {
        const results = await adminFetch<DecisionResult[]>("/admin/moderation/decisions", {
          method: "POST",
          body: { seqs, action, reasonCode: code || null, note: note || null },
        });
        const ok = results.filter((r) => r.ok).length;
        const failed = results.filter((r) => !r.ok);
        setMessage({
          text: `${action === "approve" ? "Đã duyệt" : "Đã từ chối"} ${ok} tin.${failed.length ? ` ${failed.length} tin đã được người khác xử lý.` : ""}`,
          ok: failed.length === 0,
        });
        const done = new Set(results.map((r) => r.seq));
        setItems((list) => list?.filter((i) => !done.has(i.seq)) ?? null);
        setTotal((t) => t - done.size);
        setSelected(new Set());
        setCurrent((c) => Math.max(0, Math.min(c, (items?.length ?? 1) - done.size - 1)));
        setRejecting(null);
        setReason({ code: "", note: "" });
        if ((items?.length ?? 0) - done.size === 0) await load(flag);
      } catch (e) {
        setMessage({ text: errorText(e), ok: false });
      } finally {
        setBusy(false);
      }
    },
    [items, flag, load],
  );

  // Phím tắt (không bắt khi đang gõ trong ô nhập).
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const t = e.target as HTMLElement;
      if (["INPUT", "TEXTAREA", "SELECT"].includes(t.tagName) || e.ctrlKey || e.metaKey || e.altKey || !items?.length || busy || rejecting) return;
      const key = e.key.toLowerCase();
      if (key === "j") setCurrent((c) => Math.min(c + 1, items.length - 1));
      else if (key === "k") setCurrent((c) => Math.max(c - 1, 0));
      else if (key === "a" && item) void decide([item.seq], "approve");
      else if (key === "r" && item) setRejecting([item.seq]);
      else if (key === "x" && item) toggle(item.seq);
      else return;
      e.preventDefault();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [items, item, busy, rejecting, decide, toggle]);

  const allSelected = useMemo(() => !!items?.length && items.every((i) => selected.has(i.seq)), [items, selected]);

  return (
    <div className="admin-page">
      <div className="admin-head">
        <h1>Duyệt tin ({total})</h1>
        <select className="field field-inline" value={flag} onChange={(e) => setFlag(e.target.value)} aria-label="Lọc theo lý do">
          {FLAGS.map((f) => (
            <option key={f} value={f}>
              {f ? flagLabel(f) : "Tất cả lý do"}
            </option>
          ))}
        </select>
      </div>
      <p className="muted small">Phím tắt: J / K chuyển tin · A duyệt · R từ chối · X chọn để xử lý hàng loạt.</p>
      {message && (
        <p className={`form-message${message.ok ? " ok" : ""}`} role="status">
          {message.text}
        </p>
      )}

      {selected.size > 0 && (
        <div className="bulk-bar">
          <strong>Đã chọn {selected.size} tin</strong>
          <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void decide([...selected], "approve")}>
            Duyệt {selected.size} tin
          </button>
          <button type="button" className="btn btn-outline" disabled={busy} onClick={() => setRejecting([...selected])}>
            Từ chối {selected.size} tin
          </button>
          <button type="button" className="btn btn-ghost" onClick={() => setSelected(new Set())}>
            Bỏ chọn
          </button>
        </div>
      )}

      {rejecting && reasons && (
        <form
          className="admin-card form-stack"
          onSubmit={(e) => {
            e.preventDefault();
            void decide(rejecting, "reject", reason.code, reason.note);
          }}
        >
          <h2>Từ chối {rejecting.length} tin</h2>
          <ReasonPicker templates={reasons.reject} value={reason} onChange={setReason} autoFocus />
          <div className="row-actions">
            <button type="submit" className="btn btn-primary" disabled={busy || (!reason.code && !reason.note.trim())}>
              Từ chối
            </button>
            <button type="button" className="btn btn-ghost" onClick={() => setRejecting(null)}>
              Huỷ
            </button>
          </div>
        </form>
      )}

      {items === null ? (
        <p className="muted">Đang tải…</p>
      ) : items.length === 0 ? (
        <p className="empty-note">Không còn tin nào chờ duyệt. 🎉</p>
      ) : (
        <div className="split">
          <div className="split-list">
            <label className="check list-check">
              <input type="checkbox" checked={allSelected} onChange={() => setSelected(allSelected ? new Set() : new Set(items.map((i) => i.seq)))} />
              Chọn cả {items.length} tin đang hiện
            </label>
            <ul className="queue">
              {items.map((i, index) => (
                <li key={i.seq} className={index === current ? "current" : undefined}>
                  <input type="checkbox" checked={selected.has(i.seq)} onChange={() => toggle(i.seq)} aria-label={`Chọn tin ${i.title}`} />
                  <button type="button" className="queue-item" onClick={() => setCurrent(index)}>
                    {/* eslint-disable-next-line @next/next/no-img-element -- ảnh 300px đã resize */}
                    {i.images[0] ? <img src={i.images[0].small} alt="" loading="lazy" /> : <span className="thumb-empty" />}
                    <span>
                      <strong>{i.title}</strong>
                      <span className="muted small">
                        {formatPrice(i.price)} · {i.seller.displayName} · {dateTime(i.submittedAt)}
                      </span>
                      <span className="flags">
                        {i.isEdit && <span className="flag">Sửa tin</span>}
                        {i.flags.map((f) => (
                          <span key={f} className="flag">
                            {flagLabel(f)}
                          </span>
                        ))}
                      </span>
                    </span>
                  </button>
                </li>
              ))}
            </ul>
            {total > items.length && <p className="muted small">Còn {total - items.length} tin — xử lý xong danh sách này sẽ tải tiếp.</p>}
          </div>
          {item && (
            <div className="split-detail">
              <div className="row-actions sticky-actions">
                <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void decide([item.seq], "approve")}>
                  Duyệt (A)
                </button>
                <button type="button" className="btn btn-outline" disabled={busy} onClick={() => setRejecting([item.seq])}>
                  Từ chối (R)
                </button>
              </div>
              <ListingPreview item={item} />
            </div>
          )}
        </div>
      )}
    </div>
  );
}

function fetchQueue(flag: string) {
  return adminFetch<{ items: ModerationItem[]; total: number }>(`/admin/moderation/queue${flag ? `?flag=${flag}` : ""}`);
}

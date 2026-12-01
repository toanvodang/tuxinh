"use client";

import { useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import {
  adminFetch,
  dateTime,
  errorText,
  HOLD_LABELS,
  LISTING_STATUS_LABELS,
  type AdminListingDetail,
  type AdminListingRow,
  type Paged,
  type ReasonTemplates,
} from "@/lib/admin";
import { formatPrice } from "@/lib/format";
import { ListingPreview, Message, Pager, ReasonPicker } from "./shared";

/** Tìm tin (mọi trạng thái), xem lịch sử phiên bản (mục 4.6), bằng chứng cam kết (4.5), báo cáo; gỡ / khôi phục (7.4). */
export function ListingsAdmin() {
  const router = useRouter();
  const params = useSearchParams();
  const [q, setQ] = useState(params.get("q") ?? "");
  const [status, setStatus] = useState(params.get("status") ?? "");
  const [seller, setSeller] = useState(params.get("seller") ?? "");
  const [page, setPage] = useState(1);
  const [data, setData] = useState<Paged<AdminListingRow> | null>(null);
  const [seq, setSeq] = useState<number | null>(params.get("seq") ? Number(params.get("seq")) : null);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);

  const search = useCallback(async () => {
    const query = new URLSearchParams({ page: String(page) });
    if (q.trim()) query.set("q", q.trim());
    if (status) query.set("status", status);
    if (seller.trim()) query.set("seller", seller.trim());
    return adminFetch<Paged<AdminListingRow>>(`/admin/listings?${query}`);
  }, [q, status, seller, page]);

  useEffect(() => {
    search()
      .then(setData)
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
    // Chỉ tìm lại khi đổi trang/trạng thái; ô chữ tìm khi bấm Tìm.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [page, status]);

  return (
    <div className="admin-page">
      <h1>Tin đăng</h1>
      <form
        className="filter-bar"
        onSubmit={(e) => {
          e.preventDefault();
          // Đang ở trang khác: về trang 1 (effect tìm lại); đang ở trang 1: tìm ngay.
          if (page !== 1) setPage(1);
          else void search().then(setData);
        }}
      >
        <input className="field" placeholder="Số tin hoặc từ khoá tiêu đề" value={q} onChange={(e) => setQ(e.target.value)} />
        <input className="field" placeholder="Người bán: tên đăng nhập / email / SĐT" value={seller} onChange={(e) => setSeller(e.target.value)} />
        <select className="field" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }} aria-label="Trạng thái">
          <option value="">Mọi trạng thái</option>
          {Object.entries(LISTING_STATUS_LABELS).map(([k, v]) => (
            <option key={k} value={k}>
              {v}
            </option>
          ))}
        </select>
        <button type="submit" className="btn btn-primary">
          Tìm
        </button>
      </form>
      <Message value={message} />
      {seq !== null && (
        <ListingDetailPanel
          seq={seq}
          onClose={() => {
            setSeq(null);
            router.replace("/quan-tri/tin-dang");
          }}
          onChanged={() => void search().then(setData)}
        />
      )}
      {data && (
        <>
          <div className="table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th>Tin</th>
                  <th>Giá</th>
                  <th>Trạng thái</th>
                  <th>Người bán</th>
                  <th>Cập nhật</th>
                  <th>Báo cáo</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((r) => (
                  <tr key={r.seq} onClick={() => setSeq(r.seq)} className="clickable">
                    <td>
                      <span className="cell-title">
                        {/* eslint-disable-next-line @next/next/no-img-element -- ảnh 300px */}
                        {r.coverUrl ? <img src={r.coverUrl} alt="" loading="lazy" /> : <span className="thumb-empty" />}
                        <span>
                          <button type="button" className="link-btn" onClick={() => setSeq(r.seq)}>
                            {r.title}
                          </button>
                          <span className="muted small"> #{r.seq}</span>
                        </span>
                      </span>
                    </td>
                    <td>{formatPrice(r.price)}</td>
                    <td>
                      {LISTING_STATUS_LABELS[r.status] ?? r.status}
                      {r.holdReason && <span className="muted small"> ({HOLD_LABELS[r.holdReason] ?? r.holdReason})</span>}
                    </td>
                    <td>@{r.sellerUsername}</td>
                    <td>{dateTime(r.updatedAt)}</td>
                    <td>{r.openReports > 0 ? <span className="flag danger">{r.openReports}</span> : "—"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {data.items.length === 0 && <p className="empty-note">Không có tin nào khớp.</p>}
          <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>
      )}
    </div>
  );
}

function ListingDetailPanel({ seq, onClose, onChanged }: { seq: number; onClose: () => void; onChanged: () => void }) {
  const [detail, setDetail] = useState<AdminListingDetail | null>(null);
  const [reasons, setReasons] = useState<ReasonTemplates | null>(null);
  const [removing, setRemoving] = useState(false);
  const [reason, setReason] = useState({ code: "", note: "" });
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(() => adminFetch<AdminListingDetail>(`/admin/listings/${seq}`).then(setDetail), [seq]);
  useEffect(() => {
    load().catch((e) => setMessage({ text: errorText(e), ok: false }));
    adminFetch<ReasonTemplates>("/admin/moderation/reasons").then(setReasons).catch(() => undefined);
  }, [load]);

  const act = async (action: "remove" | "restore") => {
    setBusy(true);
    setMessage(null);
    try {
      await adminFetch(`/admin/listings/${seq}/${action}`, {
        method: "POST",
        body: action === "remove" ? { reasonCode: reason.code || null, note: reason.note || null } : undefined,
      });
      setMessage({ text: action === "remove" ? "Đã gỡ tin. Người bán đã được thông báo." : "Tin đã hiển thị lại.", ok: true });
      setRemoving(false);
      await load();
      onChanged();
    } catch (e) {
      setMessage({ text: errorText(e), ok: false });
    } finally {
      setBusy(false);
    }
  };

  if (!detail) return <div className="admin-card">{message ? <Message value={message} /> : <p className="muted">Đang tải…</p>}</div>;
  const l = detail.listing;
  const canRemove = !["Removed", "Deleted", "Draft"].includes(l.status);
  const canRestore = ["Removed", "Suspended"].includes(l.status);

  return (
    <section className="admin-card form-stack" aria-label={`Chi tiết tin ${l.title}`}>
      <div className="admin-head">
        <h2>Tin #{l.seq}</h2>
        <button type="button" className="btn btn-ghost" onClick={onClose}>
          Đóng ✕
        </button>
      </div>
      <Message value={message} />
      {(detail.statusReason || detail.holdReason) && (
        <p className="alert">
          {detail.holdReason ? `Tạm ẩn vì ${HOLD_LABELS[detail.holdReason] ?? detail.holdReason}.` : `Lý do: ${detail.statusReason}`}
        </p>
      )}
      <div className="row-actions">
        {canRemove && (
          <button type="button" className="btn btn-outline" onClick={() => setRemoving((r) => !r)}>
            Gỡ tin…
          </button>
        )}
        {canRestore && (
          <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void act("restore")}>
            Khôi phục / hiện lại
          </button>
        )}
      </div>
      {removing && reasons && (
        <div className="form-stack">
          <ReasonPicker templates={reasons.reject} value={reason} onChange={setReason} label="Lý do gỡ (bắt buộc)" autoFocus />
          <button type="button" className="btn btn-primary" disabled={busy || (!reason.code && !reason.note.trim())} onClick={() => void act("remove")}>
            Xác nhận gỡ tin
          </button>
        </div>
      )}
      <ListingPreview item={l} />
      <p className="muted small">
        Tạo {dateTime(detail.createdAt)} · hiển thị lần đầu {dateTime(detail.publishedAt)} · hết hạn {dateTime(detail.expiresAt)} · {detail.views} lượt xem ·{" "}
        {detail.contacts} lượt liên hệ · {detail.bumps} lần làm mới
      </p>

      <h3>Lịch sử phiên bản ({detail.versions.length})</h3>
      <ol className="history">
        {detail.versions.map((v) => (
          <li key={v.version}>
            <p>
              <strong>Bản {v.version}</strong> · {actionLabel(v.action)} · {dateTime(v.at)}
            </p>
            <p className="small">
              {v.snapshot.title} — {v.snapshot.price !== undefined ? formatPrice(v.snapshot.price) : ""} · {v.category}
            </p>
            {v.snapshot.description && <details><summary className="small">Mô tả</summary><p className="preview-desc small">{v.snapshot.description}</p></details>}
            <div className="mini-thumbs">
              {v.imageUrls.map((u) => (
                // eslint-disable-next-line @next/next/no-img-element -- ảnh 300px
                <img key={u} src={u} alt="" loading="lazy" />
              ))}
            </div>
          </li>
        ))}
      </ol>

      <h3>Bằng chứng cam kết ({detail.commitments.length})</h3>
      <ul className="small">
        {detail.commitments.map((c, i) => (
          <li key={i}>
            {dateTime(c.at)} · lời cam kết bản {c.commitmentVersion} · nội dung bản {c.contentVersion} · IP {c.ip ?? "?"} · {c.userAgent ?? ""}
          </li>
        ))}
      </ul>

      <h3>Báo cáo ({detail.reports.length})</h3>
      {detail.reports.length === 0 ? (
        <p className="muted small">Chưa có báo cáo.</p>
      ) : (
        <ul className="report-items">
          {detail.reports.map((r) => (
            <li key={r.id}>
              <strong>{r.reasonLabel}</strong> — @{r.reporterUsername}, {dateTime(r.createdAt)} · {r.status === "Open" ? "đang mở" : r.resolution}
              {r.note && <p className="quote">{r.note}</p>}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function actionLabel(action: string): string {
  return ({ create: "Đăng mới", edit: "Sửa", delete: "Người bán xoá", sold: "Đánh dấu đã bán" } as Record<string, string>)[action] ?? action;
}

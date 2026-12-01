"use client";

import { useCallback, useEffect, useState } from "react";
import { adminFetch, dateTime, errorText, type AuditRow } from "@/lib/admin";
import { Message } from "./shared";

/** Nhật ký thao tác quản trị (mục 7.4): chỉ đọc — DB chặn sửa/xoá. */
export function AuditLog() {
  const [rows, setRows] = useState<AuditRow[]>([]);
  const [next, setNext] = useState<number | null>(null);
  const [filters, setFilters] = useState({ action: "", targetType: "", targetId: "" });
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(
    async (before: number | null) => {
      setLoading(true);
      try {
        const q = new URLSearchParams();
        Object.entries(filters).forEach(([k, v]) => v.trim() && q.set(k, v.trim()));
        if (before) q.set("before", String(before));
        const page = await adminFetch<{ items: AuditRow[]; nextBefore: number | null }>(`/admin/audit?${q}`);
        setRows((r) => (before ? [...r, ...page.items] : page.items));
        setNext(page.nextBefore);
      } catch (e) {
        setMessage({ text: errorText(e), ok: false });
      } finally {
        setLoading(false);
      }
    },
    [filters],
  );

  useEffect(() => {
    adminFetch<{ items: AuditRow[]; nextBefore: number | null }>("/admin/audit")
      .then((page) => {
        setRows(page.items);
        setNext(page.nextBefore);
      })
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  return (
    <div className="admin-page">
      <h1>Nhật ký quản trị</h1>
      <form
        className="filter-bar"
        onSubmit={(e) => {
          e.preventDefault();
          void load(null);
        }}
      >
        <input className="field" placeholder="Thao tác (vd: listing., user.lock)" value={filters.action} onChange={(e) => setFilters({ ...filters, action: e.target.value })} />
        <select className="field" value={filters.targetType} onChange={(e) => setFilters({ ...filters, targetType: e.target.value })} aria-label="Đối tượng">
          <option value="">Mọi đối tượng</option>
          {["listing", "user", "keyword", "setting", "page", "banner", "menu", "category", "attribute", "province", "ward"].map((t) => (
            <option key={t} value={t}>
              {t}
            </option>
          ))}
        </select>
        <input className="field" placeholder="Mã đối tượng (số tin, Id...)" value={filters.targetId} onChange={(e) => setFilters({ ...filters, targetId: e.target.value })} />
        <button type="submit" className="btn btn-primary">
          Lọc
        </button>
      </form>
      <Message value={message} />
      <div className="table-wrap">
        <table className="admin-table">
          <thead>
            <tr>
              <th>Thời điểm</th>
              <th>Người làm</th>
              <th>Thao tác</th>
              <th>Đối tượng</th>
              <th>Trước → Sau</th>
              <th>Lý do</th>
              <th>IP</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td className="nowrap">{dateTime(r.at)}</td>
                <td>{r.actorName}</td>
                <td>
                  <code>{r.action}</code>
                </td>
                <td className="small">
                  {r.targetType} {r.targetId}
                </td>
                <td className="small diff">
                  {r.before !== null && r.before !== undefined && <pre>{JSON.stringify(r.before, null, 1)}</pre>}
                  {r.after !== null && r.after !== undefined && <pre className="after">{JSON.stringify(r.after, null, 1)}</pre>}
                </td>
                <td className="small">{r.reason}</td>
                <td className="small">{r.ip}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {rows.length === 0 && !loading && <p className="empty-note">Chưa có thao tác nào.</p>}
      {next && (
        <button type="button" className="btn btn-outline" disabled={loading} onClick={() => void load(next)}>
          Xem thêm
        </button>
      )}
    </div>
  );
}

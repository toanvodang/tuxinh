"use client";

import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { adminFetch, dateTime, errorText, ROLE_LABELS, type AdminRole, type AdminUserDetail, type AdminUserRow, type Paged } from "@/lib/admin";
import { useAdminRole } from "./AdminShell";
import { Message, Pager } from "./shared";

/** Quản lý người dùng (mục 7.2): tìm, xem, khoá / mở khoá (lý do + thời hạn), huy hiệu, vai trò quản trị. */
export function UsersAdmin() {
  const router = useRouter();
  const params = useSearchParams();
  const [q, setQ] = useState("");
  const [status, setStatus] = useState("");
  const [role, setRole] = useState("");
  const [page, setPage] = useState(1);
  const [data, setData] = useState<Paged<AdminUserRow> | null>(null);
  const [id, setId] = useState<string | null>(params.get("id"));
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);

  const search = useCallback(async () => {
    const query = new URLSearchParams({ page: String(page) });
    if (q.trim()) query.set("q", q.trim());
    if (status) query.set("status", status);
    if (role) query.set("role", role);
    return adminFetch<Paged<AdminUserRow>>(`/admin/users?${query}`);
  }, [q, status, role, page]);

  useEffect(() => {
    search()
      .then(setData)
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
    // eslint-disable-next-line react-hooks/exhaustive-deps -- ô chữ tìm khi bấm Tìm
  }, [page, status, role]);

  return (
    <div className="admin-page">
      <h1>Người dùng</h1>
      <form
        className="filter-bar"
        onSubmit={(e) => {
          e.preventDefault();
          // Đang ở trang khác: về trang 1 (effect tìm lại); đang ở trang 1: tìm ngay.
          if (page !== 1) setPage(1);
          else void search().then(setData);
        }}
      >
        <input className="field" placeholder="Email, SĐT, tên đăng nhập hoặc tên hiển thị" value={q} onChange={(e) => setQ(e.target.value)} />
        <select className="field" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }} aria-label="Trạng thái">
          <option value="">Mọi trạng thái</option>
          <option value="active">Đang hoạt động</option>
          <option value="locked">Đang bị khoá</option>
        </select>
        <select className="field" value={role} onChange={(e) => { setRole(e.target.value); setPage(1); }} aria-label="Vai trò">
          <option value="">Mọi vai trò</option>
          <option value="any">Tài khoản quản trị</option>
          {Object.entries(ROLE_LABELS).map(([k, v]) => (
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
      {id && (
        <UserPanel
          id={id}
          onClose={() => {
            setId(null);
            router.replace("/quan-tri/nguoi-dung");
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
                  <th>Tài khoản</th>
                  <th>Email / SĐT</th>
                  <th>Trạng thái</th>
                  <th>Vai trò</th>
                  <th>Tham gia</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((u) => (
                  <tr key={u.id} className="clickable" onClick={() => setId(u.id)}>
                    <td>
                      <button type="button" className="link-btn" onClick={() => setId(u.id)}>
                        {u.displayName}
                      </button>
                      <span className="muted small"> @{u.username}</span>
                      {u.isFoundingSeller && <span className="flag">Shop sáng lập</span>}
                    </td>
                    <td className="small">
                      {u.email ?? "—"}
                      {u.emailVerified ? " ✓" : ""}
                      <br />
                      {u.phone ?? "—"}
                      {u.phoneVerified ? " ✓" : ""}
                    </td>
                    <td>{u.status === "Locked" ? <span className="flag danger">Khoá {u.lockedUntil ? `đến ${dateTime(u.lockedUntil)}` : "vĩnh viễn"}</span> : "Hoạt động"}</td>
                    <td>{u.adminRole ? ROLE_LABELS[u.adminRole] : "—"}</td>
                    <td>{dateTime(u.createdAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {data.items.length === 0 && <p className="empty-note">Không tìm thấy tài khoản nào.</p>}
          <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>
      )}
    </div>
  );
}

function UserPanel({ id, onClose, onChanged }: { id: string; onClose: () => void; onChanged: () => void }) {
  const myRole = useAdminRole();
  const [detail, setDetail] = useState<AdminUserDetail | null>(null);
  const [lockReason, setLockReason] = useState("");
  const [lockDays, setLockDays] = useState("7");
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    adminFetch<AdminUserDetail>(`/admin/users/${id}`)
      .then(setDetail)
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, [id]);

  const call = async (path: string, method: string, body: unknown, done: string) => {
    if (busy) return;
    setBusy(true);
    setMessage(null);
    try {
      const result = await adminFetch<AdminUserDetail | null>(`/admin/users/${id}${path}`, { method, body });
      if (result) setDetail(result);
      else setDetail(await adminFetch<AdminUserDetail>(`/admin/users/${id}`));
      setMessage({ text: done, ok: true });
      onChanged();
    } catch (e) {
      setMessage({ text: errorText(e), ok: false });
    } finally {
      setBusy(false);
    }
  };

  if (!detail) return <div className="admin-card">{message ? <Message value={message} /> : <p className="muted">Đang tải…</p>}</div>;
  const u = detail.user;

  return (
    <section className="admin-card form-stack" aria-label={`Tài khoản ${u.displayName}`}>
      <div className="admin-head">
        <h2>
          {u.displayName} <span className="muted">@{u.username}</span>
        </h2>
        <button type="button" className="btn btn-ghost" onClick={onClose}>
          Đóng ✕
        </button>
      </div>
      <Message value={message} />
      <p className="small">
        {u.email ?? "không có email"} {u.emailVerified ? "(đã xác thực)" : "(chưa xác thực)"} · SĐT {u.phone ?? "—"}{" "}
        {u.phoneVerified ? "(đã xác thực)" : ""} · tham gia {dateTime(u.createdAt)} · {detail.activeSessions} phiên đang đăng nhập (gần nhất{" "}
        {dateTime(detail.lastSeenAt)}) · đăng nhập bằng: {["mật khẩu", ...detail.logins].join(", ")}
        {u.adminRole ? ` · ${ROLE_LABELS[u.adminRole]}${u.twoFactorEnabled ? " (đã bật 2FA)" : " (chưa bật 2FA)"}` : ""}
      </p>
      <p className="row-actions">
        <Link href={`/quan-tri/tin-dang?seller=${u.id}`} className="btn btn-outline">
          Tin của người này
        </Link>
        <Link href={`/shop/${u.username}`} className="btn btn-ghost" target="_blank">
          Trang shop ↗
        </Link>
      </p>

      {u.status === "Locked" ? (
        <div className="alert alert-strong form-stack">
          <p>
            Đang khoá {u.lockedUntil ? `đến ${dateTime(u.lockedUntil)}` : "vĩnh viễn"} (từ {dateTime(detail.lockedAt)}). Lý do: {u.lockReason}
          </p>
          <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void call("/unlock", "POST", undefined, "Đã mở khoá. Tin bị tạm ẩn sẽ hiện lại.")}>
            Mở khoá
          </button>
        </div>
      ) : (
        <form
          className="admin-subcard form-stack"
          onSubmit={(e) => {
            e.preventDefault();
            void call("/lock", "POST", { reason: lockReason, days: lockDays === "forever" ? null : Number(lockDays) }, "Đã khoá tài khoản, đăng xuất mọi thiết bị, tạm ẩn tin đang hiển thị.");
          }}
        >
          <h3>Khoá tài khoản</h3>
          <div className="form-row">
            <label htmlFor="lock-reason">Lý do (người dùng sẽ thấy)</label>
            <input id="lock-reason" className="field" maxLength={500} value={lockReason} onChange={(e) => setLockReason(e.target.value)} required minLength={5} />
          </div>
          <div className="form-row">
            <label htmlFor="lock-days">Thời hạn</label>
            <select id="lock-days" className="field" value={lockDays} onChange={(e) => setLockDays(e.target.value)}>
              {[1, 3, 7, 14, 30].map((d) => (
                <option key={d} value={d}>
                  {d} ngày
                </option>
              ))}
              {myRole === "admin" && <option value="365">1 năm</option>}
              {myRole === "admin" && <option value="forever">Vĩnh viễn</option>}
            </select>
          </div>
          <button type="submit" className="btn btn-outline" disabled={busy}>
            Khoá tài khoản
          </button>
        </form>
      )}

      <label className="check">
        <input
          type="checkbox"
          checked={u.isFoundingSeller}
          disabled={busy}
          onChange={(e) => void call("/badges", "PUT", { foundingSeller: e.target.checked }, "Đã cập nhật huy hiệu.")}
        />
        Huy hiệu “Shop sáng lập”
      </label>

      {myRole === "admin" && (
        <div className="admin-subcard form-stack">
          <h3>Quyền quản trị</h3>
          <select
            className="field"
            aria-label="Vai trò"
            value={u.adminRole ?? ""}
            disabled={busy}
            onChange={(e) => {
              const role = (e.target.value || null) as AdminRole | null;
              if (window.confirm(role ? `Cấp vai trò “${ROLE_LABELS[role]}” cho ${u.displayName}?` : `Thu hồi quyền quản trị của ${u.displayName}?`))
                void call("/role", "PUT", { role }, "Đã cập nhật vai trò.");
            }}
          >
            <option value="">Người dùng thường</option>
            {Object.entries(ROLE_LABELS).map(([k, v]) => (
              <option key={k} value={k}>
                {v}
              </option>
            ))}
          </select>
          {u.twoFactorEnabled && (
            <button
              type="button"
              className="btn btn-ghost"
              disabled={busy}
              onClick={() =>
                window.confirm("Đặt lại 2FA? Người này phải cài lại ứng dụng xác thực ở lần vào trang quản trị kế tiếp.") &&
                void call("/reset-2fa", "POST", undefined, "Đã đặt lại 2FA.")
              }
            >
              Đặt lại xác thực 2 lớp (mất điện thoại)
            </button>
          )}
        </div>
      )}

      <h3>Nhật ký tài khoản (30 dòng gần nhất)</h3>
      <ul className="small audit-mini">
        {detail.recentAudit.map((a, i) => (
          <li key={i}>
            {dateTime(a.at)} · {a.action}
            {a.field ? ` · ${a.field}: ${a.oldValue ?? "∅"} → ${a.newValue ?? "∅"}` : ""} · {a.ip ?? ""} {a.device ?? ""}
          </li>
        ))}
      </ul>
    </section>
  );
}

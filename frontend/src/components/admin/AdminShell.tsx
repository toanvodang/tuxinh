"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { createContext, useCallback, useContext, useEffect, useState } from "react";
import { adminFetch, errorText, MFA_EVENT, ROLE_LABELS, type AdminRole, type TwoFactorSetup, type TwoFactorStatus } from "@/lib/admin";
import { ApiError, apiFetch, loadMe, useMe } from "@/lib/client";
import { loginUrl } from "@/lib/loginReason";

const AdminContext = createContext<{ role: AdminRole }>({ role: "editor" });

/** Vai trò của người đang dùng trang quản trị (để ẩn nút không đủ quyền — API vẫn kiểm lại). */
export function useAdminRole(): AdminRole {
  return useContext(AdminContext).role;
}

const NAV: { href: string; label: string; roles: AdminRole[] }[] = [
  { href: "/quan-tri", label: "Tổng quan", roles: ["admin", "moderator", "editor"] },
  { href: "/quan-tri/thong-ke", label: "Thống kê", roles: ["admin", "moderator"] },
  { href: "/quan-tri/duyet-tin", label: "Duyệt tin", roles: ["admin", "moderator"] },
  { href: "/quan-tri/bao-cao", label: "Báo cáo vi phạm", roles: ["admin", "moderator"] },
  { href: "/quan-tri/tin-dang", label: "Tin đăng", roles: ["admin", "moderator"] },
  { href: "/quan-tri/nguoi-dung", label: "Người dùng", roles: ["admin", "moderator"] },
  { href: "/quan-tri/tu-khoa", label: "Từ khoá cấm", roles: ["admin", "moderator"] },
  { href: "/quan-tri/noi-dung", label: "Nội dung", roles: ["admin", "editor"] },
  { href: "/quan-tri/danh-muc", label: "Danh mục", roles: ["admin", "moderator", "editor"] },
  { href: "/quan-tri/cau-hinh", label: "Cấu hình", roles: ["admin", "moderator", "editor"] },
  { href: "/quan-tri/nhat-ky", label: "Nhật ký", roles: ["admin"] },
];

/**
 * Khung trang quản trị (mục 7.1): chỉ tài khoản có vai trò quản trị; bắt buộc cài 2FA, mỗi phiên đăng nhập nhập mã một lần.
 * Mọi kiểm tra quyền thật nằm ở API — ở đây chỉ để dẫn người dùng tới đúng màn hình.
 */
export function AdminShell({ children }: { children: React.ReactNode }) {
  const router = useRouter();
  const pathname = usePathname();
  const { status, me } = useMe();
  const [mfa, setMfa] = useState<TwoFactorStatus | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    loadMe(true);
  }, []);
  useEffect(() => {
    if (status === "guest") router.replace(loginUrl(pathname, "quan-tri"));
  }, [status, router, pathname]);

  const refresh = useCallback(() => {
    apiFetch<TwoFactorStatus>("/me/2fa")
      .then(setMfa)
      .catch((e) => setError(errorText(e)));
  }, []);

  useEffect(() => {
    if (status === "user" && me?.adminRole) refresh();
  }, [status, me?.adminRole, refresh]);

  // API báo hết hiệu lực 2FA giữa chừng → về màn hình nhập mã.
  useEffect(() => {
    const onMfa = () => refresh();
    window.addEventListener(MFA_EVENT, onMfa);
    return () => window.removeEventListener(MFA_EVENT, onMfa);
  }, [refresh]);

  if (status !== "user" || !me) return <p className="muted admin-loading">Đang tải…</p>;
  if (!me.adminRole) {
    return (
      <div className="container prose">
        <h1>Không có quyền truy cập</h1>
        <p className="muted">Trang này chỉ dành cho tài khoản quản trị.</p>
        <Link href="/" className="btn btn-outline">
          Về trang chủ
        </Link>
      </div>
    );
  }
  if (error) return <p className="form-message admin-loading">{error}</p>;
  if (!mfa) return <p className="muted admin-loading">Đang tải…</p>;
  if (!mfa.enabled) return <TwoFactorEnroll onDone={refresh} />;
  if (!mfa.sessionVerified) return <TwoFactorVerify onDone={refresh} />;

  const role = me.adminRole;
  return (
    <AdminContext.Provider value={{ role }}>
      <div className="admin">
        <nav className="admin-nav" aria-label="Quản trị">
          <p className="admin-nav-title">
            Quản trị
            <span className="muted">
              {me.displayName} · {ROLE_LABELS[role]}
            </span>
          </p>
          <ul>
            {NAV.filter((n) => n.roles.includes(role)).map((n) => {
              const active = n.href === "/quan-tri" ? pathname === n.href : pathname.startsWith(n.href);
              return (
                <li key={n.href}>
                  <Link href={n.href} aria-current={active ? "page" : undefined}>
                    {n.label}
                  </Link>
                </li>
              );
            })}
          </ul>
          <p className="muted admin-nav-foot">2FA hiệu lực đến {new Date(mfa.verifiedUntil!).toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" })}</p>
        </nav>
        <div className="admin-main">{children}</div>
      </div>
    </AdminContext.Provider>
  );
}

/** Cài xác thực 2 lớp lần đầu: quét QR → nhập mã + mật khẩu → lưu mã khôi phục. */
function TwoFactorEnroll({ onDone }: { onDone: () => void }) {
  const { me } = useMe();
  const [setup, setSetup] = useState<TwoFactorSetup | null>(null);
  const [code, setCode] = useState("");
  const [password, setPassword] = useState("");
  const [codes, setCodes] = useState<string[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const start = async () => {
    setBusy(true);
    setError(null);
    try {
      setSetup(await apiFetch<TwoFactorSetup>("/me/2fa/setup", { method: "POST" }));
    } catch (e) {
      setError(errorText(e));
    } finally {
      setBusy(false);
    }
  };

  const enable = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const res = await apiFetch<{ recoveryCodes: string[] }>("/me/2fa/enable", {
        method: "POST",
        body: { code, currentPassword: me?.hasPassword ? password : null },
      });
      setCodes(res.recoveryCodes);
    } catch (e) {
      setError(errorText(e));
    } finally {
      setBusy(false);
    }
  };

  if (codes) {
    return (
      <div className="auth-wrap">
        <div className="auth-card form-stack">
          <h1>Lưu mã khôi phục</h1>
          <p>
            Mỗi mã dùng được <strong>một lần</strong> khi bạn mất điện thoại. Hãy chép ra nơi an toàn (trình quản lý mật khẩu, giấy cất kỹ) — mã chỉ
            hiện một lần này.
          </p>
          <ul className="recovery-codes">
            {codes.map((c) => (
              <li key={c}>
                <code>{c}</code>
              </li>
            ))}
          </ul>
          <button type="button" className="btn btn-outline" onClick={() => void navigator.clipboard?.writeText(codes.join("\n"))}>
            Sao chép tất cả
          </button>
          <button type="button" className="btn btn-primary" onClick={onDone}>
            Tôi đã lưu, vào trang quản trị
          </button>
        </div>
      </div>
    );
  }

  return (
    <div className="auth-wrap">
      <div className="auth-card form-stack">
        <h1>Bật xác thực 2 lớp</h1>
        <p className="muted">
          Tài khoản quản trị bắt buộc dùng mã từ ứng dụng xác thực (Google Authenticator, Microsoft Authenticator, 1Password…) ngoài mật khẩu.
        </p>
        {error && (
          <p className="form-message" role="alert">
            {error}
          </p>
        )}
        {!setup ? (
          <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void start()}>
            Bắt đầu cài đặt
          </button>
        ) : (
          <form className="form-stack" onSubmit={enable}>
            <ol className="steps-list">
              <li>Mở ứng dụng xác thực, chọn thêm tài khoản và quét mã QR:</li>
            </ol>
            {/* eslint-disable-next-line @next/next/no-img-element -- ảnh QR dạng data URL do API tạo */}
            <img src={setup.qrDataUrl} alt="Mã QR cài xác thực 2 lớp" className="qr" width={220} height={220} />
            <p className="muted">
              Không quét được? Nhập khoá thủ công: <code className="secret">{setup.secret}</code>
            </p>
            <div className="form-row">
              <label htmlFor="mfa-code">2. Nhập mã 6 số đang hiện trong ứng dụng</label>
              <input
                id="mfa-code"
                className="field"
                inputMode="numeric"
                autoComplete="one-time-code"
                maxLength={7}
                value={code}
                onChange={(e) => setCode(e.target.value)}
                required
              />
            </div>
            {me?.hasPassword && (
              <div className="form-row">
                <label htmlFor="mfa-password">3. Mật khẩu hiện tại</label>
                <input
                  id="mfa-password"
                  className="field"
                  type="password"
                  autoComplete="current-password"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  required
                />
              </div>
            )}
            <button type="submit" className="btn btn-primary" disabled={busy}>
              Bật xác thực 2 lớp
            </button>
          </form>
        )}
      </div>
    </div>
  );
}

function TwoFactorVerify({ onDone }: { onDone: () => void }) {
  const [code, setCode] = useState("");
  const [recovery, setRecovery] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await adminFetch("/me/2fa/verify", { method: "POST", body: { code } });
      onDone();
    } catch (err) {
      setError(err instanceof ApiError ? errorText(err) : "Không kết nối được, vui lòng thử lại.");
      setCode("");
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="auth-wrap">
      <form className="auth-card form-stack" onSubmit={submit}>
        <h1>Xác thực 2 lớp</h1>
        <p className="muted">
          {recovery ? "Nhập một mã khôi phục (dạng xxxxx-xxxxx). Mỗi mã chỉ dùng được một lần." : "Nhập mã 6 số trong ứng dụng xác thực để vào trang quản trị."}
        </p>
        {error && (
          <p className="form-message" role="alert">
            {error}
          </p>
        )}
        <input
          className="field"
          aria-label={recovery ? "Mã khôi phục" : "Mã xác thực"}
          inputMode={recovery ? "text" : "numeric"}
          autoComplete="one-time-code"
          autoFocus
          maxLength={recovery ? 12 : 7}
          value={code}
          onChange={(e) => setCode(e.target.value)}
          required
        />
        <button type="submit" className="btn btn-primary" disabled={busy}>
          Xác nhận
        </button>
        <button type="button" className="btn btn-ghost" onClick={() => setRecovery((r) => !r)}>
          {recovery ? "Dùng mã trong ứng dụng" : "Mất điện thoại? Dùng mã khôi phục"}
        </button>
      </form>
    </div>
  );
}

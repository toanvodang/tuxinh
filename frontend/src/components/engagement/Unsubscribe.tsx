"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { ApiError, apiFetch } from "@/lib/client";

type Info = { category: string; label: string };

/**
 * Trang hủy nhận email từ link trong email (mục 6.5). Không cần đăng nhập.
 * Hỏi xác nhận trước khi hủy: trình quét link của hộp thư mở link (GET) sẽ không tự hủy hộ người dùng.
 */
export function Unsubscribe({ token }: { token: string }) {
  const [info, setInfo] = useState<Info | null | "invalid">(token ? null : "invalid");
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!token) return;
    apiFetch<Info>(`/notifications/unsubscribe?t=${encodeURIComponent(token)}`)
      .then(setInfo)
      .catch(() => setInfo("invalid"));
  }, [token]);

  const confirm = async () => {
    setBusy(true);
    setError(null);
    try {
      await apiFetch<Info>("/notifications/unsubscribe", { method: "POST", body: { token } });
      setDone(true);
    } catch (e) {
      setError(e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại.");
    } finally {
      setBusy(false);
    }
  };

  if (info === null) return <p className="muted">Đang kiểm tra link…</p>;
  if (info === "invalid")
    return (
      <p className="form-message">
        Link hủy đăng ký không hợp lệ. Bạn có thể tắt email thông báo trong <Link href="/tai-khoan">Tài khoản → Cài đặt</Link>.
      </p>
    );
  if (done)
    return (
      <p className="form-message ok" role="status">
        Đã hủy nhận email về {info.label}. Thông báo vẫn hiện trên chuông khi bạn mở Tủ Xinh. Muốn nhận lại thì bật trong{" "}
        <Link href="/tai-khoan">Tài khoản → Cài đặt</Link>.
      </p>
    );

  return (
    <div className="form-stack">
      <p>
        Bạn muốn ngừng nhận email về <strong>{info.label}</strong>?
      </p>
      {error && <p className="form-message">{error}</p>}
      <div className="row-actions">
        <button type="button" className="btn btn-primary" disabled={busy} onClick={confirm}>
          {busy ? "Đang xử lý…" : "Hủy nhận email"}
        </button>
        <Link href="/" className="btn btn-ghost">
          Không, giữ nguyên
        </Link>
      </div>
      <p className="muted">Email bắt buộc về tài khoản (đặt lại mật khẩu, khoá tài khoản) vẫn được gửi.</p>
    </div>
  );
}

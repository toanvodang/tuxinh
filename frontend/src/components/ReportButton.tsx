"use client";

import { usePathname, useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { ApiError, apiFetch, loadMe, useMe } from "@/lib/client";
import { loginUrl } from "@/lib/loginReason";
import { FlagIcon } from "./Icons";

const FALLBACK_REASONS = [
  { code: "scam", label: "Lừa đảo" },
  { code: "fake", label: "Hàng giả, hàng nhái" },
  { code: "wrong_category", label: "Sai danh mục" },
  { code: "duplicate", label: "Trùng lặp" },
  { code: "offensive", label: "Nội dung phản cảm" },
  { code: "other", label: "Khác" },
];

/**
 * Nút "Báo cáo" (mục 4.7) trên trang tin và trang người bán. Phải đăng nhập (để nhận kết quả xử lý qua email).
 * Trang tin được cache công khai (ISR) nên phần đăng nhập/gửi báo cáo chạy hoàn toàn ở trình duyệt.
 */
export function ReportButton({ target, label }: { target: { listingSeq: number } | { username: string }; label: string }) {
  const router = useRouter();
  const pathname = usePathname();
  const { status } = useMe();
  const dialog = useRef<HTMLDialogElement>(null);
  const [reasons, setReasons] = useState(FALLBACK_REASONS);
  const [reason, setReason] = useState("");
  const [note, setNote] = useState("");
  const [result, setResult] = useState<{ text: string; ok: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    loadMe();
  }, []);

  const open = () => {
    if (status !== "user") {
      router.push(loginUrl(pathname, "bao-cao"));
      return;
    }
    setResult(null);
    dialog.current?.showModal();
    apiFetch<typeof FALLBACK_REASONS>("/report-reasons")
      .then(setReasons)
      .catch(() => undefined);
  };

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setResult(null);
    try {
      const path = "listingSeq" in target ? `/listings/${target.listingSeq}/reports` : `/sellers/${encodeURIComponent(target.username)}/reports`;
      const res = await apiFetch<{ message: string }>(path, { method: "POST", body: { reason, note: note.trim() || null } });
      setResult({ text: res.message, ok: true });
      setReason("");
      setNote("");
    } catch (err) {
      const text =
        err instanceof ApiError ? (err.problem.errors ? Object.values(err.problem.errors)[0]?.[0] : undefined) ?? err.problem.title : "Có lỗi xảy ra, vui lòng thử lại.";
      setResult({ text, ok: false });
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <button type="button" className="report link-like" onClick={open}>
        <FlagIcon size={20} /> {label}
      </button>
      <dialog ref={dialog} className="report-dialog" aria-labelledby="report-title" onClick={(e) => e.target === dialog.current && dialog.current?.close()}>
        <form className="form-stack" onSubmit={submit}>
          <h2 id="report-title">{label}</h2>
          {result?.ok ? (
            <p className="form-message ok" role="status">
              {result.text}
            </p>
          ) : (
            <>
              <fieldset className="form-stack">
                <legend className="sr-only">Lý do</legend>
                {reasons.map((r) => (
                  <label key={r.code} className="check">
                    <input type="radio" name="reason" value={r.code} checked={reason === r.code} onChange={() => setReason(r.code)} required />
                    {r.label}
                  </label>
                ))}
              </fieldset>
              <div className="form-row">
                <label htmlFor="report-note">Mô tả thêm{reason === "other" ? " (bắt buộc)" : " (không bắt buộc)"}</label>
                <textarea id="report-note" className="field" rows={3} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} required={reason === "other"} />
              </div>
              {result && (
                <p className="form-message" role="alert">
                  {result.text}
                </p>
              )}
            </>
          )}
          <div className="row-actions">
            {!result?.ok && (
              <button type="submit" className="btn btn-primary" disabled={busy || !reason}>
                Gửi báo cáo
              </button>
            )}
            <button type="button" className="btn btn-ghost" onClick={() => dialog.current?.close()}>
              Đóng
            </button>
          </div>
        </form>
      </dialog>
    </>
  );
}

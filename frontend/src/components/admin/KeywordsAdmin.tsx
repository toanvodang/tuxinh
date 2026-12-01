"use client";

import { useEffect, useState } from "react";
import { adminFetch, errorText, type Keyword } from "@/lib/admin";
import { Message } from "./shared";

const SEVERITY = { block: "Chặn hẳn", review: "Chỉ cảnh báo (duyệt tay)" } as const;

/**
 * Từ khoá cấm (mục 7.3): "chặn hẳn" — tin không gửi được; "chỉ cảnh báo" — tin vào hàng chờ duyệt (chế độ kết hợp).
 * Khớp không dấu, không phân biệt hoa thường, và cả kiểu viết tách "h.à.n.g g.i.ả", "h a n g".
 */
export function KeywordsAdmin() {
  const [list, setList] = useState<Keyword[] | null>(null);
  const [phrase, setPhrase] = useState("");
  const [severity, setSeverity] = useState<"block" | "review">("block");
  const [note, setNote] = useState("");
  const [test, setTest] = useState("");
  const [testResult, setTestResult] = useState<{ hits: { phrase: string; severity: string }[]; hasContactInfo: boolean } | null>(null);
  const [filter, setFilter] = useState("");
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);

  const load = () => adminFetch<Keyword[]>("/admin/keywords").then(setList);
  useEffect(() => {
    load().catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  const add = async (e: React.FormEvent) => {
    e.preventDefault();
    setMessage(null);
    try {
      await adminFetch("/admin/keywords", { method: "POST", body: { phrase, severity, note: note || null } });
      setPhrase("");
      setNote("");
      setMessage({ text: "Đã thêm. Áp dụng cho tin gửi từ bây giờ (tối đa 5 phút trên server khác).", ok: true });
      await load();
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  const update = async (k: Keyword, next: "block" | "review") => {
    try {
      await adminFetch(`/admin/keywords/${k.id}`, { method: "PUT", body: { severity: next, note: k.note } });
      await load();
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  const remove = async (k: Keyword) => {
    if (!window.confirm(`Xoá từ khoá “${k.phrase}”?`)) return;
    try {
      await adminFetch(`/admin/keywords/${k.id}`, { method: "DELETE" });
      await load();
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  const runTest = async (e: React.FormEvent) => {
    e.preventDefault();
    setTestResult(await adminFetch("/admin/keywords/test", { method: "POST", body: { text: test } }));
  };

  const shown = list?.filter((k) => !filter || k.normalized.includes(filter.toLowerCase()) || k.phrase.toLowerCase().includes(filter.toLowerCase()));

  return (
    <div className="admin-page">
      <h1>Từ khoá cấm</h1>
      <Message value={message} />
      <div className="two-col">
        <form className="admin-card form-stack" onSubmit={add}>
          <h2>Thêm từ khoá</h2>
          <input className="field" placeholder="vd: hàng fake, rep 1:1, đồ lót đã mặc" value={phrase} onChange={(e) => setPhrase(e.target.value)} required maxLength={100} />
          <select className="field" value={severity} onChange={(e) => setSeverity(e.target.value as "block" | "review")} aria-label="Mức">
            <option value="block">{SEVERITY.block}</option>
            <option value="review">{SEVERITY.review}</option>
          </select>
          <input className="field" placeholder="Ghi chú nội bộ (không bắt buộc)" value={note} onChange={(e) => setNote(e.target.value)} maxLength={200} />
          <button type="submit" className="btn btn-primary">
            Thêm
          </button>
        </form>
        <form className="admin-card form-stack" onSubmit={runTest}>
          <h2>Thử một đoạn chữ</h2>
          <textarea className="field" rows={4} value={test} onChange={(e) => setTest(e.target.value)} placeholder="Dán tiêu đề / mô tả tin để xem dính từ khoá nào" />
          <button type="submit" className="btn btn-outline">
            Kiểm tra
          </button>
          {testResult && (
            <p>
              {testResult.hits.length === 0 ? "Không dính từ khoá nào." : testResult.hits.map((h) => `“${h.phrase}” (${SEVERITY[h.severity as "block"]})`).join(", ")}
              {testResult.hasContactInfo && " · Có SĐT / link trong nội dung."}
            </p>
          )}
        </form>
      </div>
      <input className="field field-inline" placeholder="Lọc danh sách" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Lọc" />
      {shown && (
        <div className="table-wrap">
          <table className="admin-table">
            <thead>
              <tr>
                <th>Từ khoá</th>
                <th>Dạng khớp</th>
                <th>Mức</th>
                <th>Ghi chú</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {shown.map((k) => (
                <tr key={k.id}>
                  <td>{k.phrase}</td>
                  <td>
                    <code>{k.normalized}</code>
                  </td>
                  <td>
                    <select className="field field-inline" value={k.severity} onChange={(e) => void update(k, e.target.value as "block" | "review")} aria-label="Mức">
                      <option value="block">{SEVERITY.block}</option>
                      <option value="review">{SEVERITY.review}</option>
                    </select>
                  </td>
                  <td className="small">{k.note}</td>
                  <td>
                    <button type="button" className="btn btn-ghost" onClick={() => void remove(k)}>
                      Xoá
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {shown.length === 0 && <p className="empty-note">Chưa có từ khoá.</p>}
        </div>
      )}
    </div>
  );
}

/**
 * Tải file CSV dựng trên trình duyệt. UTF-8 có BOM để Excel đọc đúng tiếng Việt; số giữ dạng 1234.5 (dấu chấm thập phân).
 * Ô bắt đầu bằng = + - @ được thêm ' phía trước để Excel không chạy như công thức (CSV injection — từ khoá do người dùng gõ).
 */
export function downloadCsv(fileName: string, headers: string[], rows: (string | number | null | undefined)[][]) {
  const cell = (v: string | number | null | undefined) => {
    if (v === null || v === undefined) return "";
    if (typeof v === "number") return String(v);
    const safe = /^[=+\-@\t\r]/.test(v) ? `'${v}` : v;
    return /[",\r\n]/.test(safe) ? `"${safe.replace(/"/g, '""')}"` : safe;
  };
  const text = [headers, ...rows].map((r) => r.map(cell).join(",")).join("\r\n");
  const blob = new Blob([String.fromCharCode(0xfeff), text], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

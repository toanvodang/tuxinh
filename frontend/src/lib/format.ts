const priceFormatter = new Intl.NumberFormat("vi-VN");

/** 280000 → "280.000 đ" */
export function formatPrice(value: number): string {
  return `${priceFormatter.format(value)} đ`;
}

/** "Làm mới 3 giờ trước" — tính tại thời điểm render. */
export function timeAgo(iso: string, now: Date = new Date()): string {
  const seconds = Math.max(0, Math.round((now.getTime() - new Date(iso).getTime()) / 1000));
  if (seconds < 60) return "vừa xong";
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes} phút trước`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours} giờ trước`;
  const days = Math.floor(hours / 24);
  if (days < 30) return `${days} ngày trước`;
  const months = Math.floor(days / 30);
  return `${months} tháng trước`;
}

/** "25/11" hoặc "25/11/2025" nếu khác năm hiện tại. */
export function formatDate(iso: string, now: Date = new Date()): string {
  const d = new Date(iso);
  const day = String(d.getDate()).padStart(2, "0");
  const month = String(d.getMonth() + 1).padStart(2, "0");
  return d.getFullYear() === now.getFullYear() ? `${day}/${month}` : `${day}/${month}/${d.getFullYear()}`;
}

/** "06/2025" */
export function formatMonthYear(iso: string): string {
  const d = new Date(iso);
  return `${String(d.getMonth() + 1).padStart(2, "0")}/${d.getFullYear()}`;
}

/** Khoảng cách đã được API làm tròn; ở đây chỉ hiển thị "~2 km" (mục 3.4). */
export function formatDistance(km: number | null): string | null {
  if (km == null) return null;
  return `~${String(km).replace(".", ",")} km`;
}

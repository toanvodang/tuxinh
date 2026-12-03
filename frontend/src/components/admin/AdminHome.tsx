"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { adminFetch, errorText, type ModerationSummary } from "@/lib/admin";
import { useAdminRole } from "./AdminShell";

export function AdminHome() {
  const role = useAdminRole();
  const [summary, setSummary] = useState<ModerationSummary | null>(null);
  const [error, setError] = useState<string | null>(null);
  const moderates = role !== "editor";

  useEffect(() => {
    if (!moderates) return;
    adminFetch<ModerationSummary>("/admin/moderation/summary")
      .then(setSummary)
      .catch((e) => setError(errorText(e)));
  }, [moderates]);

  return (
    <div className="admin-page">
      <h1>Tổng quan</h1>
      {error && <p className="form-message">{error}</p>}
      {moderates && (
        <div className="stat-grid">
          <Link href="/quan-tri/duyet-tin" className="stat">
            <strong>{summary?.pending ?? "…"}</strong>
            <span>Tin chờ duyệt</span>
          </Link>
          <Link href="/quan-tri/bao-cao" className="stat">
            <strong>{summary?.openReportTargets ?? "…"}</strong>
            <span>Mục bị báo cáo ({summary?.openReports ?? "…"} báo cáo)</span>
          </Link>
          <Link href="/quan-tri/tin-dang?status=Suspended" className="stat">
            <strong>{summary?.suspended ?? "…"}</strong>
            <span>Tin tạm ẩn chờ xử lý</span>
          </Link>
        </div>
      )}
      {!moderates && (
        <ul className="admin-links">
          <li>
            <Link href="/quan-tri/noi-dung">Banner, menu, trang tĩnh, ghim tin trang chủ</Link>
          </li>
        </ul>
      )}
      <p className="muted">
        Mọi thao tác trong trang quản trị đều được ghi nhật ký (người làm, đối tượng, giá trị trước/sau, thời điểm, IP) và không sửa/xoá được.
      </p>
      {moderates && (
        <p>
          <Link href="/quan-tri/thong-ke">Thống kê theo ngày/tuần/tháng, xuất CSV →</Link>
        </p>
      )}
    </div>
  );
}

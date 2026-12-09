"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useState } from "react";
import { track } from "@/lib/analytics";
import { ApiError, apiFetch, useMe } from "@/lib/client";
import { criteriaKey } from "@/lib/listingQuery";
import type { SavedSearch } from "@/lib/types";
import { loginUrl } from "@/lib/loginReason";
import { BellIcon } from "./Icons";

/**
 * Lưu bộ lọc đang xem (mục 3.5) để nhận thông báo khi có tin mới khớp. Phải đăng nhập.
 * apiQuery: điều kiện tìm phía API (không có sắp xếp / phân trang); name: tên gợi ý dựng từ bộ lọc.
 */
export function SaveSearchButton({ apiQuery, name }: { apiQuery: string; name: string }) {
  const router = useRouter();
  const pathname = usePathname();
  const search = useSearchParams();
  const { status } = useMe();
  const [saved, setSaved] = useState<SavedSearch | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const key = criteriaKey(apiQuery);

  // Đã lưu bộ lọc này rồi thì hiện "Đã lưu".
  useEffect(() => {
    if (status !== "user" || !key) return;
    let alive = true;
    apiFetch<SavedSearch[]>("/me/saved-searches")
      .then((list) => {
        if (alive) setSaved(list.find((s) => criteriaKey(s.apiQuery) === key) ?? null);
      })
      .catch(() => {});
    return () => {
      alive = false;
    };
  }, [status, key]);

  if (!key) return null;

  const webUrl = () => {
    const p = new URLSearchParams(search);
    for (const k of [...p.keys()]) if (k.startsWith("utm_")) p.delete(k);
    return p.size ? `${pathname}?${p}` : pathname;
  };

  const save = async () => {
    if (status !== "user") {
      router.push(loginUrl(webUrl(), "luu-tim-kiem"));
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const result = await apiFetch<SavedSearch>("/me/saved-searches", { method: "POST", body: { name, webUrl: webUrl(), apiQuery } });
      setSaved(result);
      track({ name: "save_search", term: new URLSearchParams(apiQuery).get("q") ?? undefined });
    } catch (e) {
      setError(e instanceof ApiError ? (e.problem.errors ? Object.values(e.problem.errors)[0]?.[0] ?? e.problem.title : e.problem.title) : "Không lưu được, vui lòng thử lại.");
    } finally {
      setBusy(false);
    }
  };

  if (saved) {
    return (
      <span className="save-search saved">
        <BellIcon size={18} /> Đã lưu tìm kiếm ·{" "}
        <Link href="/yeu-thich?tab=searches" className="link-btn">
          Quản lý
        </Link>
      </span>
    );
  }

  return (
    <span className="save-search">
      {/* Mobile: chung hàng với Gần tôi / Bộ lọc → chỉ còn nút chuông 44px cho vừa màn 320px (aria-label giữ tên đầy đủ). */}
      <button
        type="button"
        className="btn btn-outline save-search-btn"
        onClick={save}
        disabled={busy}
        aria-label="Lưu tìm kiếm"
        title="Lưu tìm kiếm – báo khi có tin mới"
      >
        <BellIcon size={18} />
        <span className="hide-mobile">{busy ? "Đang lưu…" : "Lưu tìm kiếm"}</span>
      </button>
      {error && (
        <small className="form-message" role="alert">
          {error}
        </small>
      )}
    </span>
  );
}

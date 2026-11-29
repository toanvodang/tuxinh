"use client";

import { useEffect, useRef, type MouseEvent, type ReactNode } from "react";
import { CloseIcon, FilterIcon } from "./Icons";

/**
 * Bảng lọc trượt cho mobile/tablet. Vẫn dựa trên <details> nên khi chưa tải JS bấm "Bộ lọc" vẫn mở được.
 * Có JS thì đóng được bằng: nút ×, bấm lớp nền mờ, phím Esc, và tự đóng sau khi bấm "Áp dụng" / "Đặt lại".
 * (Trước đây nền mờ là ::before của <details> → bấm vào không đóng; <details> lại giữ trạng thái mở qua
 * điều hướng phía client nên áp dụng xong bảng vẫn che màn hình.)
 */
export function FilterSheet({ children }: { children: ReactNode }) {
  const details = useRef<HTMLDetailsElement>(null);

  const close = () => {
    if (details.current) details.current.open = false;
  };

  useEffect(() => {
    const el = details.current;
    if (!el) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape" && el.open) close();
    };
    // Khoá cuộn trang phía sau khi bảng đang mở.
    const onToggle = () => document.documentElement.classList.toggle("sheet-open", el.open);
    document.addEventListener("keydown", onKey);
    el.addEventListener("toggle", onToggle);
    return () => {
      document.removeEventListener("keydown", onKey);
      el.removeEventListener("toggle", onToggle);
      document.documentElement.classList.remove("sheet-open");
    };
  }, []);

  // Bấm link trong bảng (vd "Đặt lại") cũng là rời bộ lọc → đóng.
  const onClick = (e: MouseEvent<HTMLDivElement>) => {
    if ((e.target as HTMLElement).closest("a[href]")) close();
  };

  return (
    <details ref={details} className="filter-sheet hide-desktop">
      <summary className="btn btn-outline">
        <FilterIcon size={18} /> Bộ lọc
      </summary>
      <div className="filter-sheet-backdrop" onClick={close} aria-hidden="true" />
      <div className="filter-sheet-panel" role="dialog" aria-modal="true" aria-label="Bộ lọc" onSubmit={close} onClick={onClick}>
        <div className="filter-sheet-head">
          <strong>Bộ lọc</strong>
          <button type="button" className="icon-btn" onClick={close} aria-label="Đóng bộ lọc">
            <CloseIcon size={22} />
          </button>
        </div>
        {children}
      </div>
    </details>
  );
}

"use client";

import Form from "next/form";
import { useRef, type ChangeEvent, type ReactNode } from "react";

/**
 * Vỏ form bộ lọc. Dùng next/form: gửi form GET thành điều hướng phía client (không tải lại trang, giữ vị trí cuộn).
 * autoSubmit (thanh lọc desktop): chọn ô/size/khu vực là lọc ngay; ô nhập số chờ ngừng gõ ~0,9 giây.
 * Không có JS: vẫn là form GET bình thường, bấm "Áp dụng" để lọc.
 */
export function FilterFormShell({
  action,
  autoSubmit,
  className,
  children,
}: {
  action: string;
  autoSubmit: boolean;
  className?: string;
  children: ReactNode;
}) {
  const form = useRef<HTMLFormElement>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const onChange = (e: ChangeEvent<HTMLFormElement>) => {
    if (!autoSubmit) return;
    const target = e.target as unknown as HTMLInputElement | HTMLSelectElement;
    const isTyping =
      target instanceof HTMLInputElement && (target.type === "text" || target.type === "search" || target.inputMode === "numeric");
    if (timer.current) clearTimeout(timer.current);
    if (isTyping) {
      timer.current = setTimeout(() => form.current?.requestSubmit(), 900);
    } else {
      form.current?.requestSubmit();
    }
  };

  return (
    <Form
      ref={form}
      action={action}
      scroll={false}
      className={className}
      aria-label="Bộ lọc"
      onChange={onChange}
      data-autosubmit={autoSubmit ? "true" : undefined}
    >
      {children}
    </Form>
  );
}

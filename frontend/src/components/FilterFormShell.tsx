"use client";

import { useRouter } from "next/navigation";
import { useRef, useTransition, type ChangeEvent, type FormEvent, type ReactNode } from "react";
import { cleanFilterParams } from "@/lib/listingQuery";

/**
 * Vỏ form bộ lọc. Có JS: chặn gửi form, tự dựng URL gọn (bỏ ô trống, đảo Từ/Đến ngược) rồi điều hướng
 * phía client (không tải lại trang, giữ vị trí cuộn).
 * autoSubmit (thanh lọc desktop): chọn ô/size/khu vực là lọc ngay; ô nhập số chờ ngừng gõ ~0,9 giây.
 * Không có JS: vẫn là form GET bình thường, bấm "Áp dụng" để lọc (server tự bỏ qua ô trống / đảo khoảng).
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
  const router = useRouter();
  const form = useRef<HTMLFormElement>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const [pending, startTransition] = useTransition();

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

  const onSubmit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (timer.current) clearTimeout(timer.current);
    const data = new FormData(e.currentTarget);
    const qs = cleanFilterParams([...data.entries()].map(([k, v]) => [k, typeof v === "string" ? v : ""] as [string, string]));
    const url = qs.size ? `${action}?${qs}` : action;
    startTransition(() => router.push(url, { scroll: false }));
  };

  return (
    <form
      ref={form}
      action={action}
      method="get"
      className={className}
      aria-label="Bộ lọc"
      aria-busy={pending || undefined}
      onChange={onChange}
      onSubmit={onSubmit}
      data-autosubmit={autoSubmit ? "true" : undefined}
    >
      {children}
    </form>
  );
}

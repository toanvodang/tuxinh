"use client";

import { useRouter } from "next/navigation";
import { useRef, useState, useTransition, type ChangeEvent, type FocusEvent, type FormEvent, type ReactNode } from "react";
import { cleanFilterParams, filterStateKey } from "@/lib/listingQuery";

const isTypingField = (el: EventTarget | null): el is HTMLInputElement =>
  el instanceof HTMLInputElement && (el.type === "text" || el.type === "search" || el.inputMode === "numeric");

/**
 * Vỏ form bộ lọc. Có JS: chặn gửi form, tự dựng URL gọn (bỏ ô trống, đảo Từ/Đến ngược) rồi điều hướng
 * phía client (không tải lại trang, giữ vị trí cuộn).
 *
 * autoSubmit (thanh lọc desktop):
 * - Ô chọn / size / khu vực: lọc ngay.
 * - Ô nhập số (giá, vòng eo): chỉ lọc khi rời ô hoặc bấm Enter. Không lọc theo hẹn giờ — người dùng hay dừng
 *   tay giữa chừng (gõ "150" rồi nghĩ thêm mấy số 0) và sẽ bị lọc theo giá dở dang.
 *
 * urlKey: khoá bộ lọc của URL hiện tại. Form chỉ dựng lại (nạp giá trị mới từ URL) khi URL đổi từ nơi khác
 * (Đặt lại, nút Back, link). URL đổi do chính form này gửi thì giữ nguyên form — không thì ô đang gõ / vừa
 * bấm sang bị thay bằng ô mới, mất focus và nuốt phím.
 *
 * Không có JS: vẫn là form GET bình thường, bấm "Áp dụng" để lọc (server tự bỏ qua ô trống / đảo khoảng).
 */
export function FilterFormShell({
  action,
  autoSubmit,
  urlKey,
  className,
  children,
}: {
  action: string;
  autoSubmit: boolean;
  urlKey: string;
  className?: string;
  children: ReactNode;
}) {
  const router = useRouter();
  const form = useRef<HTMLFormElement>(null);
  const dirty = useRef<HTMLInputElement | null>(null);
  const [pending, startTransition] = useTransition();

  // Khoá bộ lọc form này vừa tự gửi; khoá URL khớp nó thì không dựng lại form.
  const [selfKey, setSelfKey] = useState<string | null>(null);
  const [sync, setSync] = useState({ urlKey, generation: 0 });
  if (sync.urlKey !== urlKey) {
    setSync({ urlKey, generation: urlKey === selfKey ? sync.generation : sync.generation + 1 });
  }

  const onChange = (e: ChangeEvent<HTMLFormElement>) => {
    if (!autoSubmit) return;
    if (isTypingField(e.target)) {
      dirty.current = e.target; // chờ rời ô / Enter
    } else {
      form.current?.requestSubmit();
    }
  };

  const onBlur = (e: FocusEvent<HTMLFormElement>) => {
    // Kiểu của React ghi target là form, thực tế là ô vừa rời (focusout nổi bọt lên form).
    if (autoSubmit && dirty.current && (e.target as EventTarget) === dirty.current) form.current?.requestSubmit();
  };

  const onSubmit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    dirty.current = null;
    const data = new FormData(e.currentTarget);
    const { params, swapped } = cleanFilterParams(
      [...data.entries()].map(([k, v]) => [k, typeof v === "string" ? v : ""] as [string, string]),
    );
    // Đã đảo Từ/Đến: để form dựng lại cho ô hiện đúng giá trị đã đảo.
    setSelfKey(swapped ? null : filterStateKey(params));
    const url = params.size ? `${action}?${params}` : action;
    startTransition(() => router.push(url, { scroll: false }));
  };

  return (
    <form
      key={sync.generation}
      ref={form}
      action={action}
      method="get"
      className={className}
      aria-label="Bộ lọc"
      aria-busy={pending || undefined}
      onChange={onChange}
      onBlur={onBlur}
      onSubmit={onSubmit}
      data-autosubmit={autoSubmit ? "true" : undefined}
    >
      {children}
    </form>
  );
}

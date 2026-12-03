"use client";

import { useRouter } from "next/navigation";
import {
  createContext,
  useContext,
  useEffect,
  useRef,
  useState,
  useTransition,
  type ChangeEvent,
  type FocusEvent,
  type FormEvent,
  type ReactNode,
} from "react";
import { cleanFilterParams, filterStateKey, toApiQuery, toSearchParams } from "@/lib/listingQuery";
import type { ListingCount } from "@/lib/types";

const API_URL = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5080";

/** Sự kiện các ô tự dựng (khu vực, phường/xã) phát lên form khi đổi giá trị — ô ẩn không có sự kiện "change". */
export const FILTER_CHANGE_EVENT = "tx-filter-change";

const isTypingField = (el: EventTarget | null): el is HTMLInputElement =>
  el instanceof HTMLInputElement && (el.type === "text" || el.type === "search" || el.inputMode === "numeric");

type CountState = { status: "idle" } | { status: "loading" } | { status: "done"; result: ListingCount };

const CountContext = createContext<CountState>({ status: "idle" });

/**
 * Vỏ form bộ lọc. Có JS: chặn gửi form, tự dựng URL gọn (bỏ ô trống, đảo Từ/Đến ngược) rồi điều hướng
 * phía client (không tải lại trang, giữ vị trí cuộn).
 *
 * autoSubmit (thanh lọc desktop):
 * - Ô chọn / size / khu vực: lọc ngay.
 * - Ô nhập số (giá, vòng eo): chỉ lọc khi rời ô hoặc bấm Enter. Không lọc theo hẹn giờ — người dùng hay dừng
 *   tay giữa chừng (gõ "150" rồi nghĩ thêm mấy số 0) và sẽ bị lọc theo giá dở dang.
 *
 * Không autoSubmit (bảng lọc mobile): mỗi lần đổi lựa chọn thì đếm trước số tin khớp, nút "Áp dụng" thành
 * "Xem 23 tin" (mục 3.2) — người dùng biết trước bộ lọc có quá hẹp không.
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
  categorySlug,
  className,
  children,
}: {
  action: string;
  autoSubmit: boolean;
  urlKey: string;
  categorySlug?: string;
  className?: string;
  children: ReactNode;
}) {
  const router = useRouter();
  const form = useRef<HTMLFormElement>(null);
  const dirty = useRef<HTMLInputElement | null>(null);
  const [pending, startTransition] = useTransition();
  const [count, setCount] = useState<CountState>({ status: "idle" });
  const countTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const countAbort = useRef<AbortController | null>(null);

  // Khoá bộ lọc form này vừa tự gửi; khoá URL khớp nó thì không dựng lại form.
  const [selfKey, setSelfKey] = useState<string | null>(null);
  const [sync, setSync] = useState({ urlKey, generation: 0 });
  if (sync.urlKey !== urlKey) {
    setSync({ urlKey, generation: urlKey === selfKey ? sync.generation : sync.generation + 1 });
    setCount({ status: "idle" });
  }

  const currentParams = () => {
    const data = new FormData(form.current!);
    return cleanFilterParams([...data.entries()].map(([k, v]) => [k, typeof v === "string" ? v : ""] as [string, string]));
  };

  // Đếm sau 300 ms kể từ thay đổi cuối; huỷ lượt đếm cũ còn đang chạy.
  const scheduleCount = () => {
    if (autoSubmit || !form.current) return;
    if (countTimer.current) clearTimeout(countTimer.current);
    countTimer.current = setTimeout(async () => {
      countAbort.current?.abort();
      const ctrl = new AbortController();
      countAbort.current = ctrl;
      const query = toApiQuery(toSearchParams(currentParams().params), categorySlug);
      query.delete("limit");
      query.delete("sort");
      setCount({ status: "loading" });
      try {
        const res = await fetch(`${API_URL}/api/v1/listings/count?${query}`, { signal: ctrl.signal, headers: { Accept: "application/json" } });
        if (!res.ok) throw new Error(String(res.status));
        setCount({ status: "done", result: (await res.json()) as ListingCount });
      } catch (e) {
        if (!(e instanceof DOMException && e.name === "AbortError")) setCount({ status: "idle" });
      }
    }, 300);
  };

  // Ô khu vực / phường xã báo đổi bằng sự kiện riêng (xem FILTER_CHANGE_EVENT).
  useEffect(() => {
    const el = form.current;
    if (!el) return;
    const on = () => scheduleCount();
    el.addEventListener(FILTER_CHANGE_EVENT, on);
    return () => el.removeEventListener(FILTER_CHANGE_EVENT, on);
  });

  useEffect(
    () => () => {
      if (countTimer.current) clearTimeout(countTimer.current);
      countAbort.current?.abort();
    },
    [],
  );

  const onChange = (e: ChangeEvent<HTMLFormElement>) => {
    if (!autoSubmit) {
      scheduleCount();
      return;
    }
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
    const { params, swapped } = currentParams();
    // Đã đảo Từ/Đến: để form dựng lại cho ô hiện đúng giá trị đã đảo.
    setSelfKey(swapped ? null : filterStateKey(params));
    const url = params.size ? `${action}?${params}` : action;
    startTransition(() => router.push(url, { scroll: false }));
  };

  return (
    <CountContext.Provider value={count}>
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
    </CountContext.Provider>
  );
}

/** Nút "Áp dụng" của bộ lọc: sau khi đổi lựa chọn (bảng lọc mobile) hiện số tin sẽ ra — "Xem 23 tin". */
export function ApplyButton() {
  const count = useContext(CountContext);
  let label = "Áp dụng";
  if (count.status === "loading") label = "Đang đếm…";
  else if (count.status === "done") {
    const { count: n, capped, fuzzy } = count.result;
    label = n === 0 ? "Không có tin phù hợp" : `Xem ${capped ? `${n.toLocaleString("vi-VN")}+` : n.toLocaleString("vi-VN")} tin${fuzzy ? " gần đúng" : ""}`;
  }
  return (
    <button type="submit" className="btn btn-primary btn-rect" aria-live="polite">
      {label}
    </button>
  );
}

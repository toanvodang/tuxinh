"use client";

import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useId, useRef, useState, type InputHTMLAttributes, type KeyboardEvent } from "react";
import { normalizeVi } from "@/lib/text";
import type { SearchSuggestion } from "@/lib/types";

export type SearchInputProps = InputHTMLAttributes<HTMLInputElement>;

const API_URL = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5080";
const RECENT_KEY = "tx_recent_searches";
const MAX_RECENT = 8;

type Item = { text: string; kind: "recent" | "category" | "term"; url: string | null };

function readRecent(): string[] {
  try {
    const v = JSON.parse(localStorage.getItem(RECENT_KEY) ?? "[]") as unknown;
    return Array.isArray(v) ? v.filter((x): x is string => typeof x === "string").slice(0, MAX_RECENT) : [];
  } catch {
    return [];
  }
}

/** Lịch sử tìm gần đây (mục 3.3): chỉ lưu trên trình duyệt này, không gửi lên server. */
export function rememberSearch(term: string) {
  const t = term.trim().replace(/\s+/g, " ");
  if (t.length < 2) return;
  try {
    const key = normalizeVi(t);
    const next = [t, ...readRecent().filter((x) => normalizeVi(x) !== key)].slice(0, MAX_RECENT);
    localStorage.setItem(RECENT_KEY, JSON.stringify(next));
  } catch {
    // localStorage bị chặn: bỏ qua.
  }
}

/**
 * Ô tìm kiếm (mục 3.3): giữ từ khoá đang tìm (trang /tim-kiem) để sửa tiếp; khi gõ thì gợi ý danh mục + từ khoá hay
 * được tìm; khi ô trống thì hiện lịch sử tìm gần đây. Combobox theo chuẩn ARIA (↑ ↓ Enter Esc).
 * Chưa có JS: vẫn là ô nhập của form GET bình thường.
 */
export function SearchQueryInput(props: SearchInputProps) {
  const pathname = usePathname();
  const params = useSearchParams();
  const onSearch = pathname === "/tim-kiem";
  const value = onSearch ? (params.get("q") ?? "") : "";
  // Gõ từ khoá mới ở trang tìm kiếm thì giữ kiểu sắp xếp đang chọn. Bỏ "nearest" (cần toạ độ, từ khoá mới không mang theo).
  const sort = params.get("sort");
  const keepSort = onSearch && sort && sort !== "newest" && sort !== "nearest" && /^[a-z_]{1,20}$/.test(sort) ? sort : null;
  // key: đổi từ khoá (điều hướng phía client) thì dựng lại ô với giá trị mới.
  return <Combobox key={value} initial={value} keepSort={keepSort} {...props} />;
}

function Combobox({ initial, keepSort, ...props }: SearchInputProps & { initial: string; keepSort: string | null }) {
  const router = useRouter();
  const listId = useId();
  const input = useRef<HTMLInputElement>(null);
  const [text, setText] = useState(initial);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(-1);
  const [recent, setRecent] = useState<string[]>([]);
  const [suggestions, setSuggestions] = useState<SearchSuggestion[]>([]);

  // Gửi form (Enter / bấm kính lúp) → ghi lịch sử.
  useEffect(() => {
    const form = input.current?.form;
    if (!form) return;
    const onSubmit = () => {
      rememberSearch(input.current?.value ?? "");
      setOpen(false);
    };
    form.addEventListener("submit", onSubmit);
    return () => form.removeEventListener("submit", onSubmit);
  }, []);

  // Gợi ý từ API sau 150 ms ngừng gõ; huỷ lượt cũ.
  const term = text.trim();
  useEffect(() => {
    if (!open || term.length === 0) return;
    const ctrl = new AbortController();
    const timer = setTimeout(() => {
      fetch(`${API_URL}/api/v1/search/suggest?q=${encodeURIComponent(term)}`, { signal: ctrl.signal, headers: { Accept: "application/json" } })
        .then((r) => (r.ok ? (r.json() as Promise<SearchSuggestion[]>) : []))
        .then(setSuggestions)
        .catch(() => {});
    }, 150);
    return () => {
      clearTimeout(timer);
      ctrl.abort();
    };
  }, [open, term]);

  const key = normalizeVi(term);
  const items: Item[] =
    term.length === 0
      ? recent.map((t) => ({ text: t, kind: "recent" as const, url: null }))
      : [
          ...recent.filter((t) => normalizeVi(t).includes(key) && normalizeVi(t) !== key).slice(0, 3).map((t) => ({ text: t, kind: "recent" as const, url: null })),
          ...suggestions.map((s) => ({ ...s })),
        ];
  const show = open && items.length > 0;

  const choose = (item: Item) => {
    setOpen(false);
    if (item.kind === "category" && item.url) {
      router.push(item.url);
      return;
    }
    setText(item.text);
    rememberSearch(item.text);
    router.push(`/tim-kiem?q=${encodeURIComponent(item.text)}${keepSort ? `&sort=${keepSort}` : ""}`);
  };

  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      setOpen(true);
      setActive((i) => Math.min(i + 1, items.length - 1));
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      setActive((i) => Math.max(i - 1, -1));
    } else if (e.key === "Enter" && show && active >= 0 && items[active]) {
      e.preventDefault();
      choose(items[active]);
    } else if (e.key === "Escape") {
      setOpen(false);
    }
  };

  return (
    <>
      {keepSort && <input type="hidden" name="sort" value={keepSort} />}
      <input
        {...props}
        ref={input}
        value={text}
        role="combobox"
        aria-expanded={show}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={show && active >= 0 ? `${listId}-${active}` : undefined}
        onChange={(e) => {
          setText(e.target.value);
          setActive(-1);
          setOpen(true);
        }}
        onFocus={() => {
          setRecent(readRecent());
          setOpen(true);
        }}
        onBlur={() => setOpen(false)}
        onKeyDown={onKeyDown}
      />
      {show && (
        <ul id={listId} role="listbox" className="suggest-list" aria-label="Gợi ý tìm kiếm">
          {items.map((item, i) => (
            <li
              key={`${item.kind}:${item.text}`}
              id={`${listId}-${i}`}
              role="option"
              aria-selected={i === active}
              className={`suggest-item suggest-${item.kind}`}
              // mousedown: chọn trước khi ô nhập mất focus (blur đóng danh sách).
              onMouseDown={(e) => {
                e.preventDefault();
                choose(item);
              }}
              onMouseEnter={() => setActive(i)}
            >
              <span className="suggest-kind">{item.kind === "recent" ? "Gần đây" : item.kind === "category" ? "Danh mục" : "Gợi ý"}</span>
              <span>{item.text}</span>
            </li>
          ))}
          {term.length === 0 && (
            <li
              role="option"
              aria-selected={false}
              className="suggest-item suggest-clear"
              onMouseDown={(e) => {
                e.preventDefault();
                try {
                  localStorage.removeItem(RECENT_KEY);
                } catch {}
                setRecent([]);
              }}
            >
              Xoá lịch sử tìm kiếm
            </li>
          )}
        </ul>
      )}
    </>
  );
}

"use client";

import { useId, useMemo, useState, type KeyboardEvent } from "react";
import { normalizeVi } from "@/lib/text";
import type { Ward } from "@/lib/types";
import { CloseIcon } from "./Icons";

/** Bỏ chữ "Phường/Xã/Đặc khu" ở đầu để "ben nghe" xếp "Phường Bến Nghé" lên trước. */
const stripPrefix = (norm: string) => norm.replace(/^(phuong|xa|dac khu|thi tran)\s+/, "");

/**
 * Chọn phường/xã bằng cách gõ (không dấu cũng được): "ben thanh", "tan dinh"...
 * Combobox theo chuẩn ARIA (phím ↑ ↓ Enter Esc), cùng giao diện với ProvinceCombobox.
 * Đổi tỉnh thì cha gắn key mới để ô tự xoá.
 */
export function WardCombobox({
  id,
  wards,
  value,
  onChange,
  disabled = false,
  placeholder = "Chọn phường/xã",
  invalid = false,
}: {
  id: string;
  wards: Ward[];
  value: string;
  onChange: (code: string) => void;
  disabled?: boolean;
  placeholder?: string;
  invalid?: boolean;
}) {
  const listId = useId();
  const selected = wards.find((w) => w.code === value) ?? null;
  const [query, setQuery] = useState(selected?.name ?? "");
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);

  const index = useMemo(() => wards.map((w) => ({ ward: w, norm: normalizeVi(w.name) })), [wards]);

  const options = useMemo(() => {
    const q = normalizeVi(query);
    if (!q || (selected && query === selected.name)) return wards;
    const starts: Ward[] = [];
    const contains: Ward[] = [];
    for (const { ward, norm } of index) {
      if (stripPrefix(norm).startsWith(q) || norm.startsWith(q)) starts.push(ward);
      else if (norm.includes(q)) contains.push(ward);
    }
    return [...starts, ...contains];
  }, [index, wards, query, selected]);

  const choose = (w: Ward | null) => {
    setQuery(w?.name ?? "");
    setOpen(false);
    onChange(w?.code ?? "");
  };

  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      setOpen(true);
      setActive((i) => Math.min(i + 1, options.length - 1));
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      setActive((i) => Math.max(i - 1, 0));
    } else if (e.key === "Enter") {
      if (open && options[active]) {
        e.preventDefault();
        choose(options[active]);
      }
    } else if (e.key === "Escape") {
      setOpen(false);
      setQuery(selected?.name ?? "");
    }
  };

  return (
    <div className="combobox">
      <input
        id={id}
        className="field combobox-input"
        type="text"
        role="combobox"
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && options[active] ? `${listId}-${active}` : undefined}
        aria-invalid={invalid ? true : undefined}
        autoComplete="off"
        disabled={disabled}
        placeholder={placeholder}
        title="Gõ tên phường/xã, không dấu cũng được"
        value={query}
        onFocus={(e) => {
          e.currentTarget.select();
          setOpen(true);
        }}
        onChange={(e) => {
          setQuery(e.target.value);
          setActive(0);
          setOpen(true);
        }}
        onBlur={() => {
          // Trễ một nhịp để kịp nhận cú bấm vào lựa chọn.
          setTimeout(() => {
            setOpen(false);
            setQuery(selected?.name ?? "");
          }, 150);
        }}
        onKeyDown={onKeyDown}
      />
      {selected && !disabled && (
        <button
          type="button"
          className="combobox-clear"
          aria-label="Bỏ chọn phường/xã"
          // Giữ focus ở ô nhập: nếu ô mất focus, onBlur sẽ đặt lại tên phường cũ sau khi đã xoá.
          onMouseDown={(e) => e.preventDefault()}
          onClick={() => choose(null)}
        >
          <CloseIcon size={16} />
        </button>
      )}
      {open && !disabled && (
        <ul id={listId} role="listbox" className="combobox-list">
          {options.length === 0 && <li className="combobox-empty">Không có phường/xã phù hợp</li>}
          {options.map((w, i) => (
            <li
              key={w.code}
              id={`${listId}-${i}`}
              role="option"
              aria-selected={w.code === value}
              className={i === active ? "is-active" : undefined}
              onMouseDown={(e) => e.preventDefault()}
              onMouseEnter={() => setActive(i)}
              onClick={() => choose(w)}
            >
              {w.name}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

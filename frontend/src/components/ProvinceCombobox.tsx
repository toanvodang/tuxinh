"use client";

import { useId, useMemo, useRef, useState, useSyncExternalStore, type KeyboardEvent } from "react";
import { PROVINCE_ALIASES } from "@/lib/provinceAliases";
import { normalizeVi } from "@/lib/text";
import type { Province } from "@/lib/types";
import { CloseIcon } from "./Icons";

const subscribeNoop = () => () => {};
/** Bỏ mọi ký tự không phải chữ/số: "tp.hcm" → "tphcm", "sai gon" → "saigon" (khớp cả "Saigon"). */
const compact = (s: string) => s.replace(/[^a-z0-9]/g, "");

/**
 * Chọn tỉnh/thành bằng cách gõ: "ha noi", "hcm", "da nang" đều ra (không dấu, viết tắt TP.HCM).
 * Combobox theo chuẩn ARIA (phím ↑ ↓ Enter Esc). Trước khi JS chạy: hiện <select> thường để vẫn lọc được.
 */
export function ProvinceCombobox({
  provinces,
  defaultValue,
  id,
  emptyLabel = "Toàn quốc",
  onChange,
}: {
  provinces: Province[];
  defaultValue?: string;
  id: string;
  /** Chữ khi chưa chọn tỉnh: "Toàn quốc" (bộ lọc) hoặc "Chọn tỉnh/thành" (form đăng tin). */
  emptyLabel?: string;
  onChange?: (code: string | null) => void;
}) {
  const isClient = useSyncExternalStore(
    subscribeNoop,
    () => true,
    () => false,
  );
  const listId = useId();
  const input = useRef<HTMLInputElement>(null);
  const initial = provinces.find((p) => p.code === defaultValue) ?? null;
  const [selected, setSelected] = useState<Province | null>(initial);
  const [query, setQuery] = useState(initial?.name ?? "");
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);

  // Mỗi tỉnh: tên chính, tên ngắn và tên gọi khác (tên tỉnh cũ trước sáp nhập, "Sài Gòn", "Đà Lạt"…), đã bỏ dấu sẵn.
  const index = useMemo(
    () =>
      provinces.map((p) => ({
        province: p,
        names: [p.name, p.shortName, ...(PROVINCE_ALIASES[p.code] ?? [])].map((raw, i) => {
          const norm = normalizeVi(raw);
          return { raw, isAlias: i >= 2, norm, compact: compact(norm) };
        }),
      })),
    [provinces],
  );

  // hints: tỉnh khớp qua tên gọi khác → hiện tên đó cạnh lựa chọn ("TP. Hồ Chí Minh · Bình Dương") để khỏi thắc mắc.
  const { options, hints } = useMemo(() => {
    const q = normalizeVi(query);
    const hints = new Map<string, string>();
    if (!q || (selected && query === selected.name)) return { options: [null, ...provinces] as (Province | null)[], hints }; // null = "Toàn quốc"
    const qc = compact(q);
    const byName: Province[] = [];
    const byAlias: Province[] = [];
    for (const { province, names } of index) {
      const hit = names.find((n) => n.norm.includes(q) || (qc && n.compact.includes(qc)));
      if (!hit) continue;
      if (hit.isAlias) {
        hints.set(province.code, hit.raw);
        byAlias.push(province);
      } else {
        byName.push(province);
      }
    }
    return { options: [...byName, ...byAlias] as (Province | null)[], hints };
  }, [index, provinces, query, selected]);

  if (!isClient) {
    return (
      <div className="select-wrap">
        <select id={id} name="province" className="field" defaultValue={defaultValue ?? ""}>
          <option value="">{emptyLabel}</option>
          {provinces.map((p) => (
            <option key={p.code} value={p.code}>
              {p.name}
            </option>
          ))}
        </select>
      </div>
    );
  }

  const choose = (p: Province | null) => {
    setSelected(p);
    setQuery(p?.name ?? "");
    setOpen(false);
    onChange?.(p?.code ?? null);
    // Ô ẩn đổi giá trị không phát sự kiện "change": tự gửi form nếu đang ở chế độ lọc ngay.
    const form = input.current?.form;
    if (form?.dataset.autosubmit === "true") {
      setTimeout(() => form.requestSubmit(), 0);
    }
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
      if (open && options[active] !== undefined) {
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
      <input type="hidden" name="province" value={selected?.code ?? ""} />
      <input
        ref={input}
        id={id}
        className="field combobox-input"
        type="text"
        role="combobox"
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && options[active] !== undefined ? `${listId}-${active}` : undefined}
        autoComplete="off"
        placeholder={emptyLabel}
        title="Gõ tên tỉnh/thành, kể cả tên cũ (vd: Bình Dương, Sài Gòn)"
        value={query}
        onFocus={(e) => {
          e.currentTarget.select();
          setOpen(true);
        }}
        onChange={(e) => {
          e.stopPropagation(); // không kích hoạt "lọc ngay" khi đang gõ tên tỉnh
          setQuery(e.target.value);
          setActive(0);
          setOpen(true);
        }}
        onBlur={() => {
          // Trễ một nhịp để kịp nhận cú bấm vào lựa chọn.
          setTimeout(() => {
            setOpen(false);
            setQuery((q) => (selected && q === selected.name ? q : (selected?.name ?? "")));
          }, 150);
        }}
        onKeyDown={onKeyDown}
      />
      {selected && (
        <button type="button" className="combobox-clear" aria-label="Bỏ chọn tỉnh" onClick={() => choose(null)}>
          <CloseIcon size={16} />
        </button>
      )}
      {open && (
        <ul id={listId} role="listbox" className="combobox-list">
          {options.length === 0 && <li className="combobox-empty">Không có tỉnh/thành phù hợp</li>}
          {options.map((p, i) => (
            <li
              key={p?.code ?? "all"}
              id={`${listId}-${i}`}
              role="option"
              aria-selected={(p?.code ?? "") === (selected?.code ?? "")}
              className={i === active ? "is-active" : undefined}
              onMouseDown={(e) => e.preventDefault()}
              onMouseEnter={() => setActive(i)}
              onClick={() => choose(p)}
            >
              {p?.name ?? emptyLabel}
              {p && hints.has(p.code) && <span className="combobox-hint">· {hints.get(p.code)}</span>}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

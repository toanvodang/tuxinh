"use client";

import { useRef, useState } from "react";
import type { Province, Ward } from "@/lib/types";
import { FILTER_CHANGE_EVENT } from "./FilterFormShell";
import { ProvinceCombobox } from "./ProvinceCombobox";

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5080";

/**
 * Lọc khu vực (mục 3.2): tỉnh/thành (gõ để chọn) → phường/xã (mô hình 2 cấp mới). Đổi tỉnh thì bỏ phường đang chọn
 * và tải danh sách phường của tỉnh mới. Danh sách phường của tỉnh trên URL do server gửi sẵn (chạy cả khi chưa có JS).
 */
export function PlaceFilter({
  idPrefix,
  provinces,
  province,
  ward,
  initialWards,
}: {
  idPrefix: string;
  provinces: Province[];
  province?: string;
  ward?: string;
  initialWards: Ward[];
}) {
  const box = useRef<HTMLDivElement>(null);
  const latest = useRef(province ?? null);
  const [code, setCode] = useState<string | null>(province ?? null);
  const [wards, setWards] = useState<Ward[]>(initialWards);
  const [wardCode, setWardCode] = useState(ward ?? "");

  const onProvince = (next: string | null) => {
    latest.current = next;
    setCode(next);
    setWardCode("");
    setWards([]);
    box.current?.closest("form")?.dispatchEvent(new Event(FILTER_CHANGE_EVENT));
    if (!next) return;
    fetch(`${API_URL}/api/v1/locations/provinces/${encodeURIComponent(next)}/wards`, { headers: { Accept: "application/json" } })
      .then((r) => (r.ok ? (r.json() as Promise<Ward[]>) : []))
      .then((list) => {
        if (latest.current === next) setWards(list); // đã đổi sang tỉnh khác trong lúc tải: bỏ kết quả cũ
      })
      .catch(() => {});
  };

  return (
    <div ref={box} style={{ display: "grid", gap: 8 }}>
      <ProvinceCombobox id={`${idPrefix}-province`} provinces={provinces} defaultValue={province} onChange={onProvince} />
      {code && (
        <div className="select-wrap">
          <select
            id={`${idPrefix}-ward`}
            name="ward"
            className="field"
            aria-label="Phường/xã"
            value={wardCode}
            onChange={(e) => setWardCode(e.target.value)}
            disabled={wards.length === 0}
          >
            <option value="">{wards.length === 0 ? "Đang tải phường/xã…" : "Tất cả phường/xã"}</option>
            {wards.map((w) => (
              <option key={w.code} value={w.code}>
                {w.name}
              </option>
            ))}
          </select>
        </div>
      )}
    </div>
  );
}

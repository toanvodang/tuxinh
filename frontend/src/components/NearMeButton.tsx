"use client";

import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useState } from "react";
import { MapPinIcon } from "./Icons";

/**
 * "Gần tôi" (mục 3.4): chỉ xin vị trí khi người dùng bấm. Toạ độ làm tròn 3 chữ số (~100 m) trước khi đưa lên URL,
 * không lưu ở đâu cả. Từ chối thì người dùng vẫn chọn tỉnh/phường trong bộ lọc.
 */
export function NearMeButton() {
  const router = useRouter();
  const pathname = usePathname();
  const search = useSearchParams();
  const [message, setMessage] = useState<string | null>(null);

  const locate = () => {
    if (!("geolocation" in navigator)) {
      setMessage("Trình duyệt không hỗ trợ lấy vị trí. Hãy chọn tỉnh/thành trong bộ lọc.");
      return;
    }
    setMessage("Đang lấy vị trí…");
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        const params = new URLSearchParams(search.toString());
        params.set("lat", pos.coords.latitude.toFixed(3));
        params.set("lng", pos.coords.longitude.toFixed(3));
        params.set("sort", "nearest");
        if (!params.get("radiusKm")) params.set("radiusKm", "10");
        setMessage(null);
        router.push(`${pathname}?${params}`);
      },
      () => setMessage("Không lấy được vị trí. Hãy chọn tỉnh/thành trong bộ lọc."),
      { enableHighAccuracy: false, timeout: 10000, maximumAge: 600000 },
    );
  };

  return (
    <div className="near-me">
      <button type="button" className="btn btn-outline" onClick={locate}>
        <MapPinIcon size={18} /> Gần tôi
      </button>
      {message && (
        <p className="muted" role="status" style={{ margin: "6px 0 0", fontSize: 14 }}>
          {message}
        </p>
      )}
    </div>
  );
}

"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { GA_ID, loadAnalytics, onOpenCookieSettings, openCookieSettings, setConsent, useConsent } from "@/lib/analytics";

/**
 * Banner đồng ý cookie phân tích (mục 8). Chỉ hiện khi có cấu hình GA. Đồng ý → nạp GA4; từ chối → không nạp gì.
 * Hai nút ngang hàng (từ chối dễ như đồng ý). Đổi ý: link "Cài đặt cookie" ở chân trang.
 */
export function CookieConsent() {
  const consent = useConsent();
  const [reopened, setReopened] = useState(false);

  useEffect(() => {
    if (consent === "granted") loadAnalytics();
  }, [consent]);

  useEffect(() => onOpenCookieSettings(() => setReopened(true)), []);

  if (!GA_ID || (consent !== null && !reopened)) return null;

  const choose = (analytics: boolean) => {
    setConsent(analytics);
    setReopened(false);
  };

  return (
    <div className="cookie-banner" role="dialog" aria-live="polite" aria-label="Cài đặt cookie">
      <p>
        Tủ Xinh dùng cookie phân tích (Google Analytics) để biết trang nào hữu ích và cải thiện trải nghiệm. Không dùng cho quảng cáo. Cookie cần thiết cho đăng nhập luôn được
        bật. <Link href="/chinh-sach-bao-mat">Chính sách bảo mật</Link>
      </p>
      {reopened && consent !== null && (
        <p className="muted small">Hiện tại: {consent === "granted" ? "đã đồng ý" : "đã từ chối"} cookie phân tích.</p>
      )}
      <div className="row-actions">
        <button type="button" className="btn btn-outline" onClick={() => choose(false)}>
          Từ chối
        </button>
        <button type="button" className="btn btn-primary" onClick={() => choose(true)}>
          Đồng ý
        </button>
      </div>
    </div>
  );
}

/** Mục ở chân trang để mở lại banner (rút lại đồng ý). Không cấu hình GA thì không hiện. */
export function CookieSettingsLink() {
  if (!GA_ID) return null;
  return (
    <li>
      <button type="button" className="link-btn footer-cookie" onClick={openCookieSettings}>
        Cài đặt cookie
      </button>
    </li>
  );
}

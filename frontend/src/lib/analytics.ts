import { useSyncExternalStore } from "react";

/**
 * Đo lường truy cập (mục 8): Google Analytics 4, CHỈ nạp sau khi người dùng đồng ý cookie phân tích
 * (Nghị định 13/2023 về dữ liệu cá nhân). Chưa đồng ý / từ chối: không tải script Google, mọi sự kiện bị bỏ.
 * Không cấu hình NEXT_PUBLIC_GA_ID (dev, staging): tắt hẳn, không hiện banner.
 *
 * Lượt xem trang: GA4 tự ghi khi URL đổi (Enhanced measurement → "Page changes based on browser history events"),
 * nên không phải gọi tay khi chuyển trang trong Next.
 */
export const GA_ID = process.env.NEXT_PUBLIC_GA_ID || "";

const KEY = "tx_cookie_consent";
const OPEN_EVENT = "tx:cookie-settings";
const VERSION = 1;

export type Consent = "granted" | "denied" | null;

type Stored = { v: number; analytics: boolean; at: string };

declare global {
  interface Window {
    dataLayer?: unknown[];
    gtag?: (...args: unknown[]) => void;
  }
}

let current: Consent | undefined;
const listeners = new Set<() => void>();

function read(): Consent {
  try {
    const raw = localStorage.getItem(KEY);
    if (!raw) return null;
    const s = JSON.parse(raw) as Stored;
    return s.v === VERSION ? (s.analytics ? "granted" : "denied") : null;
  } catch {
    return null;
  }
}

function getConsent(): Consent {
  current ??= read();
  return current;
}

function subscribe(cb: () => void) {
  listeners.add(cb);
  return () => listeners.delete(cb);
}

/** null: chưa chọn (hiện banner). Phía server luôn coi như đã chọn để không render banner vào HTML cache. */
export function useConsent(): Consent {
  return useSyncExternalStore(subscribe, getConsent, () => "denied");
}

export function setConsent(analytics: boolean) {
  const value: Stored = { v: VERSION, analytics, at: new Date().toISOString() };
  try {
    localStorage.setItem(KEY, JSON.stringify(value));
  } catch {
    // Trình duyệt chặn localStorage: chỉ nhớ trong phiên.
  }
  current = analytics ? "granted" : "denied";
  listeners.forEach((l) => l());
  if (analytics) loadAnalytics();
  else revokeAnalytics();
}

/** Mở lại banner (link "Cài đặt cookie" ở chân trang). */
export function openCookieSettings() {
  window.dispatchEvent(new Event(OPEN_EVENT));
}

export function onOpenCookieSettings(cb: () => void): () => void {
  window.addEventListener(OPEN_EVENT, cb);
  return () => window.removeEventListener(OPEN_EVENT, cb);
}

let loaded = false;

export function loadAnalytics() {
  if (!GA_ID || loaded || typeof window === "undefined" || getConsent() !== "granted") return;
  loaded = true;
  window.dataLayer = window.dataLayer ?? [];
  window.gtag = function gtag() {
    // gtag.js đọc đúng đối tượng `arguments`, không phải mảng.
    // eslint-disable-next-line prefer-rest-params
    window.dataLayer!.push(arguments);
  };
  window.gtag("consent", "default", { analytics_storage: "granted", ad_storage: "denied", ad_user_data: "denied", ad_personalization: "denied" });
  window.gtag("js", new Date());
  window.gtag("config", GA_ID);
  const s = document.createElement("script");
  s.async = true;
  s.src = `https://www.googletagmanager.com/gtag/js?id=${encodeURIComponent(GA_ID)}`;
  document.head.appendChild(s);
}

function revokeAnalytics() {
  window.gtag?.("consent", "update", { analytics_storage: "denied" });
  // Xoá cookie _ga* đã đặt (trên tên miền hiện tại và tên miền cha).
  const host = location.hostname;
  const domains = ["", host, `.${host.split(".").slice(-2).join(".")}`];
  for (const name of document.cookie.split(";").map((c) => c.split("=")[0].trim())) {
    if (!name.startsWith("_ga")) continue;
    for (const d of domains) {
      document.cookie = `${name}=; Max-Age=0; path=/${d ? `; domain=${d}` : ""}`;
    }
  }
}

/**
 * Sự kiện (mục 8). Tên theo chuẩn GA4 khi có (sign_up, search, view_item, add_to_wishlist, share),
 * còn lại tự đặt: post_listing, bump_listing, contact_seller, save_search.
 */
export type AnalyticsEvent =
  | { name: "sign_up"; method: "email" | "facebook" | "zalo" }
  | { name: "post_listing"; seq: number; status: string }
  | { name: "bump_listing"; seq: number }
  | { name: "search"; term: string; results: boolean }
  | { name: "view_item"; seq: number }
  | { name: "contact_seller"; seq: number; method: "call" | "zalo" | "reveal" }
  | { name: "add_to_wishlist"; seq: number }
  | { name: "share"; seq?: number; method: string }
  | { name: "save_search"; term?: string };

export function track(e: AnalyticsEvent) {
  if (!GA_ID || typeof window === "undefined" || getConsent() !== "granted") return;
  loadAnalytics();
  const { name, ...rest } = e;
  const params: Record<string, unknown> = {};
  if ("seq" in rest && rest.seq !== undefined) {
    params.item_id = String(rest.seq);
    if (name === "view_item" || name === "add_to_wishlist") params.items = [{ item_id: String(rest.seq) }];
    if (name === "share") params.content_type = "listing";
  }
  if ("method" in rest) params.method = rest.method;
  if ("status" in rest) params.listing_status = rest.status;
  if ("term" in rest && rest.term) params.search_term = rest.term;
  if ("results" in rest) params.has_results = rest.results;
  window.gtag!("event", name, params);
}

"use client";

import { useEffect, useSyncExternalStore } from "react";
import { MonitorIcon, MoonIcon, SunIcon } from "./Icons";
import { THEME_STORAGE_KEY, type ThemePreference } from "./theme";

const ORDER: ThemePreference[] = ["system", "light", "dark"];
const LABEL: Record<ThemePreference, string> = {
  system: "Giao diện: theo hệ thống",
  light: "Giao diện: sáng",
  dark: "Giao diện: tối",
};

function apply(pref: ThemePreference) {
  const dark = pref === "dark" || (pref === "system" && window.matchMedia("(prefers-color-scheme: dark)").matches);
  document.documentElement.dataset.theme = dark ? "dark" : "light";
  document.documentElement.dataset.themePref = pref;
}

// Nguồn sự thật là thuộc tính data-theme-pref trên <html> (script đầu trang đã đặt trước khi React chạy).
function subscribe(onChange: () => void) {
  const observer = new MutationObserver(onChange);
  observer.observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme-pref"] });
  return () => observer.disconnect();
}

const readPref = () => (document.documentElement.dataset.themePref as ThemePreference | undefined) ?? "system";

/** Bấm để xoay vòng: Theo hệ thống → Sáng → Tối. Ghi nhớ trên trình duyệt. */
export function ThemeToggle() {
  // Server không biết lựa chọn của người dùng → null (hiện icon mặc định), tránh lệch khi hydrate.
  const pref = useSyncExternalStore(subscribe, readPref, () => null);

  useEffect(() => {
    if (pref !== "system") return;
    const media = window.matchMedia("(prefers-color-scheme: dark)");
    const onChange = () => apply("system");
    media.addEventListener("change", onChange);
    return () => media.removeEventListener("change", onChange);
  }, [pref]);

  const next = () => {
    const value = ORDER[(ORDER.indexOf(pref ?? "system") + 1) % ORDER.length];
    try {
      localStorage.setItem(THEME_STORAGE_KEY, value);
    } catch {
      // Trình duyệt chặn lưu trữ (chế độ riêng tư): vẫn đổi được trong phiên này.
    }
    apply(value);
  };

  const label = LABEL[pref ?? "system"];
  return (
    <button type="button" className="icon-btn" onClick={next} aria-label={label} title={label}>
      {pref === "light" ? <SunIcon /> : pref === "dark" ? <MoonIcon /> : pref === "system" ? <MonitorIcon /> : <MoonIcon />}
    </button>
  );
}

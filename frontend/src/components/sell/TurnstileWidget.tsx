"use client";

import { useEffect, useRef } from "react";

const SITE_KEY = process.env.NEXT_PUBLIC_TURNSTILE_SITE_KEY ?? "";

type Turnstile = {
  render: (el: HTMLElement, options: Record<string, unknown>) => string;
  reset: (id: string) => void;
  remove: (id: string) => void;
};

declare global {
  interface Window {
    turnstile?: Turnstile;
  }
}

let scriptLoading: Promise<void> | null = null;

function loadScript(): Promise<void> {
  scriptLoading ??= new Promise((resolve, reject) => {
    const s = document.createElement("script");
    s.src = "https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit";
    s.async = true;
    s.onload = () => resolve();
    s.onerror = () => reject(new Error("turnstile"));
    document.head.appendChild(s);
  });
  return scriptLoading;
}

export const captchaEnabled = SITE_KEY !== "";

/**
 * Cloudflare Turnstile chế độ "managed": đa số người dùng không phải làm gì, chỉ hiện thử thách khi nghi ngờ (mục 4.1).
 * Không cấu hình NEXT_PUBLIC_TURNSTILE_SITE_KEY (máy dev) thì không hiện gì, API cũng bỏ qua kiểm tra.
 */
export function TurnstileWidget({ onToken, resetSignal }: { onToken: (token: string | null) => void; resetSignal: number }) {
  const box = useRef<HTMLDivElement>(null);
  const widget = useRef<string | null>(null);
  const callback = useRef(onToken);
  useEffect(() => {
    callback.current = onToken;
  }, [onToken]);

  useEffect(() => {
    if (!captchaEnabled) return;
    let cancelled = false;
    loadScript()
      .then(() => {
        if (cancelled || !box.current || !window.turnstile) return;
        widget.current = window.turnstile.render(box.current, {
          sitekey: SITE_KEY,
          language: "vi",
          appearance: "interaction-only",
          callback: (token: string) => callback.current(token),
          "expired-callback": () => callback.current(null),
          "error-callback": () => callback.current(null),
        });
      })
      .catch(() => callback.current(null));
    return () => {
      cancelled = true;
      if (widget.current) window.turnstile?.remove(widget.current);
    };
  }, []);

  // Token chỉ dùng được 1 lần: gửi lỗi thì lấy token mới.
  useEffect(() => {
    if (resetSignal > 0 && widget.current) {
      window.turnstile?.reset(widget.current);
      callback.current(null);
    }
  }, [resetSignal]);

  return captchaEnabled ? <div ref={box} /> : null;
}

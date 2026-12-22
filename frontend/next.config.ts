import type { NextConfig } from "next";

const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5080";
// Kho ảnh: dev là SeaweedFS (localhost:8333), production là tên miền ảnh trên Cloudflare R2.
const imageUrl = process.env.NEXT_PUBLIC_IMAGE_URL || "http://localhost:8333";
// Cloudflare Turnstile (captcha khi đăng tin): script + khung thử thách.
const turnstile = "https://challenges.cloudflare.com";
// Google Analytics 4 (mục 8): chỉ mở các domain này khi có cấu hình GA. Script chỉ được nạp sau khi người dùng đồng ý cookie.
const ga = process.env.NEXT_PUBLIC_GA_ID
  ? {
      script: " https://www.googletagmanager.com",
      connect: " https://*.google-analytics.com https://*.analytics.google.com https://*.googletagmanager.com",
      img: " https://*.google-analytics.com https://*.googletagmanager.com",
    }
  : { script: "", connect: "", img: "" };

/**
 * Content-Security-Policy.
 * script-src cần 'unsafe-inline' vì Next.js chèn script nội tuyến khi render; muốn bỏ phải dùng nonce,
 * mà nonce bắt mọi trang render động (mất ISR/cache CDN). Đánh đổi có chủ ý: vẫn chặn script từ domain lạ,
 * chặn nhúng trang vào iframe, chặn <object>, giới hạn nơi gửi form và gọi API.
 */
const csp = [
  "default-src 'self'",
  `script-src 'self' 'unsafe-inline' ${turnstile}${ga.script}` + (process.env.NODE_ENV === "development" ? " 'unsafe-eval'" : ""),
  "style-src 'self' 'unsafe-inline'",
  `img-src 'self' data: blob: ${imageUrl} https://i.ytimg.com${ga.img}`,
  "font-src 'self'",
  `connect-src 'self' ${apiUrl}${ga.connect}`,
  // www.google.com: bản đồ địa chỉ shop ở chân trang (Google Maps nhúng, không cần API key).
  `frame-src https://www.youtube-nocookie.com https://www.google.com ${turnstile}`,
  "object-src 'none'",
  "base-uri 'self'",
  "form-action 'self'",
  "frame-ancestors 'none'",
  ...(process.env.NODE_ENV === "production" ? ["upgrade-insecure-requests"] : []),
].join("; ");

const securityHeaders = [
  { key: "Content-Security-Policy", value: csp },
  { key: "X-Content-Type-Options", value: "nosniff" },
  { key: "X-Frame-Options", value: "DENY" },
  { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
  // geolocation=(self): trang tự xin vị trí cho "Gần tôi" (mục 3.4); camera=(self): chụp ảnh khi đăng tin (mục 9.2).
  { key: "Permissions-Policy", value: "geolocation=(self), camera=(self), microphone=()" },
  { key: "Strict-Transport-Security", value: "max-age=31536000; includeSubDomains; preload" },
];

const nextConfig: NextConfig = {
  // Đóng gói tối thiểu để chạy trong Docker (node server.js), image nhỏ.
  output: "standalone",
  poweredByHeader: false,
  reactStrictMode: true,
  images: {
    // Ảnh tin đã được resize sẵn 3 cỡ WebP lúc upload (mục 4.2), không bắt server Next xử lý lại.
    unoptimized: true,
  },
  async headers() {
    return [{ source: "/:path*", headers: securityHeaders }];
  },
};

export default nextConfig;

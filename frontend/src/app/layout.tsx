import type { Metadata, Viewport } from "next";
import { Be_Vietnam_Pro, Dancing_Script } from "next/font/google";
import { BottomNav } from "@/components/BottomNav";
import { CookieConsent } from "@/components/CookieConsent";
import { Footer } from "@/components/Footer";
import { Header } from "@/components/Header";
import { themeInitScript } from "@/components/theme";
import { VisitTracker } from "@/components/VisitTracker";
import { api } from "@/lib/api";
import { pageOpenGraph, SITE_DESCRIPTION, SITE_NAME, SITE_TITLE, SITE_URL } from "@/lib/site";
import "./globals.css";

// Font tự host lúc build (next/font): không gọi Google Fonts lúc chạy, không nháy font, đủ dấu tiếng Việt.
const sans = Be_Vietnam_Pro({
  subsets: ["vietnamese", "latin"],
  weight: ["400", "500", "600", "700", "800"],
  variable: "--font-sans",
  display: "swap",
});

const script = Dancing_Script({
  subsets: ["vietnamese", "latin"],
  weight: ["700"],
  variable: "--font-script",
  display: "swap",
});

export const metadata: Metadata = {
  metadataBase: new URL(SITE_URL),
  title: { default: SITE_TITLE, template: `%s | ${SITE_NAME}` },
  description: SITE_DESCRIPTION,
  applicationName: SITE_NAME,
  // Canonical "/" đặt ở trang chủ (app/page.tsx), không đặt ở đây: layout bọc mọi trang, trang nào quên khai báo
  // sẽ bị nhận nhầm là bản sao của trang chủ.
  openGraph: pageOpenGraph({ title: SITE_TITLE, description: SITE_DESCRIPTION, path: "/" }),
  twitter: { card: "summary_large_image" },
  formatDetection: { telephone: false },
  // Google Search Console (mục 8): xác minh bằng thẻ meta. Có thể xác minh bằng bản ghi DNS thay thế (khuyên dùng — phủ cả tên miền).
  ...(process.env.NEXT_PUBLIC_GSC_VERIFICATION ? { verification: { google: process.env.NEXT_PUBLIC_GSC_VERIFICATION } } : {}),
};

export const viewport: Viewport = {
  width: "device-width",
  initialScale: 1,
  viewportFit: "cover",
  themeColor: [
    { media: "(prefers-color-scheme: light)", color: "#ffffff" },
    { media: "(prefers-color-scheme: dark)", color: "#16121a" },
  ],
};

export default async function RootLayout({ children }: LayoutProps<"/">) {
  const site = await api.site();
  return (
    // suppressHydrationWarning: script bên dưới đặt data-theme trước khi React chạy.
    <html lang="vi" className={`${sans.variable} ${script.variable}`} suppressHydrationWarning>
      <head>
        <script dangerouslySetInnerHTML={{ __html: themeInitScript }} />
      </head>
      <body>
        <a href="#main" className="skip-link">
          Bỏ qua, tới nội dung chính
        </a>
        <Header />
        <main id="main">{children}</main>
        <Footer />
        <BottomNav postingOpen={site?.postingOpen ?? false} />
        <CookieConsent />
        <VisitTracker />
      </body>
    </html>
  );
}

import Link from "next/link";
import { api } from "@/lib/api";
import { SITE_NAME } from "@/lib/site";
import { CookieSettingsLink } from "./CookieConsent";
import { ThemeToggle } from "./ThemeToggle";

// Link mặc định khi API chưa chạy / lỗi (menu do biên tập sửa trong trang quản trị, mục 7.2).
const DEFAULT_LINKS = [
  { label: "Điều khoản sử dụng", url: "/dieu-khoan" },
  { label: "Chính sách bảo mật", url: "/chinh-sach-bao-mat" },
  { label: "Hỗ trợ", url: "/ho-tro" },
];

export async function Footer() {
  const site = await api.site();
  // Quy chế hoạt động chỉ dành cho sàn (mọi người đăng tin); shop tự bán thì ẩn dù menu trong CMS còn link.
  const links = (site?.footerMenu.length ? site.footerMenu : DEFAULT_LINKS).filter((l) => site?.postingOpen || l.url !== "/quy-che");
  return (
    <footer className="site-footer">
      <div className="container footer-row">
        <p style={{ margin: 0 }}>© {SITE_NAME}</p>
        {/* Mobile: nút đổi giao diện chuyển từ header xuống đây (khách chưa đăng nhập vẫn đổi được). */}
        <div className="footer-theme only-mobile">
          <span>Giao diện</span>
          <ThemeToggle />
        </div>
        <ul className="footer-links">
          {links.map((l) => (
            <li key={l.url + l.label}>
              {l.url.startsWith("/") ? <Link href={l.url}>{l.label}</Link> : <a href={l.url} rel="noopener noreferrer" target="_blank">{l.label}</a>}
            </li>
          ))}
          <CookieSettingsLink />
        </ul>
      </div>
    </footer>
  );
}

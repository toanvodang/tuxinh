import Link from "next/link";
import { SITE_NAME } from "@/lib/site";
import { ThemeToggle } from "./ThemeToggle";

export function Footer() {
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
          <li><Link href="/dieu-khoan">Điều khoản sử dụng</Link></li>
          <li><Link href="/quy-che">Quy chế hoạt động</Link></li>
          <li><Link href="/chinh-sach-bao-mat">Chính sách bảo mật</Link></li>
          <li><Link href="/ho-tro">Hỗ trợ</Link></li>
        </ul>
      </div>
    </footer>
  );
}

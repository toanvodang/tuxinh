import Link from "next/link";
import { SITE_NAME } from "@/lib/site";

export function Footer() {
  return (
    <footer className="site-footer">
      <div className="container footer-row">
        <p style={{ margin: 0 }}>© {SITE_NAME}</p>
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

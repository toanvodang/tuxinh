import Link from "next/link";
import { api } from "@/lib/api";
import { SITE_NAME } from "@/lib/site";
import { CookieSettingsLink } from "./CookieConsent";
import { ThemeToggle } from "./ThemeToggle";

// Link mặc định khi API chưa chạy / lỗi (menu do biên tập sửa trong trang quản trị, mục 7.2).
const DEFAULT_LINKS = [
  { label: "Điều khoản sử dụng", url: "/dieu-khoan" },
  { label: "Hỗ trợ", url: "/ho-tro" },
];

// Ẩn khỏi footer dù menu trong CMS còn link. Trang vẫn mở được (form đăng ký, thông báo cookie vẫn dẫn tới).
const HIDDEN_LINKS = new Set(["/chinh-sach-bao-mat"]);

/** 0901234567 → 0901 234 567 cho dễ đọc. */
function formatPhone(phone: string) {
  return phone.replace(/^(\d{4})(\d{3})(\d{3})$/, "$1 $2 $3");
}

export async function Footer() {
  const site = await api.site();
  // Quy chế hoạt động chỉ dành cho sàn (mọi người đăng tin); shop tự bán thì ẩn dù menu trong CMS còn link.
  const links = (site?.footerMenu.length ? site.footerMenu : DEFAULT_LINKS).filter(
    (l) => !HIDDEN_LINKS.has(l.url) && (site?.postingOpen || l.url !== "/quy-che"),
  );
  const phone = site?.shopPhone ?? null;
  const zalo = site?.shopZaloUrl ?? null;
  const address = site?.shopAddress ?? null;
  const hours = site?.shopHours ?? null;
  const facebook = site?.shopFacebook ?? null;
  const tiktok = site?.shopTiktok ?? null;
  const biz = site?.shopBusiness ?? null;
  // Từng mục chỉ hiện khi đã điền (vd chưa có giấy phép thì chỉ hiện MST nếu có).
  const bizParts = biz
    ? [
        biz.name,
        biz.regNo && `Giấy CN ĐKKD số ${biz.regNo}${biz.regIssued ? ` cấp ${biz.regIssued}` : ""}`,
        !biz.regNo && biz.regIssued,
        biz.taxCode && `MST: ${biz.taxCode}`,
      ].filter((x): x is string => !!x)
    : [];
  const mapQuery = address ? encodeURIComponent(address) : null;
  return (
    <footer className="site-footer">
      {(phone || zalo || address || hours || facebook || tiktok) && (
        <section className="container footer-contact" aria-labelledby="footer-contact-title">
          <div className="footer-contact-info">
            <h2 id="footer-contact-title">Liên hệ</h2>
            <ul>
              {phone && (
                <li>
                  <span className="footer-contact-label">Điện thoại</span>
                  <a href={`tel:${phone}`}>{formatPhone(phone)}</a>
                </li>
              )}
              {zalo && (
                <li>
                  <span className="footer-contact-label">Zalo</span>
                  <a href={zalo} target="_blank" rel="noopener noreferrer">
                    Nhắn Zalo cho shop
                  </a>
                </li>
              )}
              {address && (
                <li>
                  <span className="footer-contact-label">Địa chỉ</span>
                  <a href={`https://www.google.com/maps/search/?api=1&query=${mapQuery}`} target="_blank" rel="noopener noreferrer">
                    {address}
                  </a>
                </li>
              )}
              {facebook && (
                <li>
                  <span className="footer-contact-label">Facebook</span>
                  <a href={facebook} target="_blank" rel="noopener noreferrer">
                    Trang Facebook của shop
                  </a>
                </li>
              )}
              {tiktok && (
                <li>
                  <span className="footer-contact-label">TikTok</span>
                  <a href={tiktok} target="_blank" rel="noopener noreferrer">
                    {tiktok.match(/\/(@[^/?#]+)/)?.[1] ?? "Kênh TikTok của shop"}
                  </a>
                </li>
              )}
              {hours && (
                <li>
                  <span className="footer-contact-label">Giờ mở cửa</span>
                  <span className="footer-contact-value">{hours}</span>
                </li>
              )}
            </ul>
          </div>
          {mapQuery && (
            <iframe
              className="footer-map"
              title={`Bản đồ: ${address}`}
              src={`https://www.google.com/maps?q=${mapQuery}&output=embed`}
              loading="lazy"
              referrerPolicy="no-referrer-when-downgrade"
            />
          )}
        </section>
      )}
      {bizParts.length > 0 && <p className="container footer-business">{bizParts.join(" · ")}</p>}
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

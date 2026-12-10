import Link from "next/link";
import { api } from "@/lib/api";
import { categoryPath, SITE_NAME, SITE_TAGLINE } from "@/lib/site";
import { AccountButton } from "./AccountButton";
import { HangerIcon, HeartIcon, MenuIcon, PlusIcon } from "./Icons";
import { HeaderCategories } from "./HeaderCategories";
import { NotificationBell } from "./NotificationBell";
import { PostLink } from "./PostLink";
import { SearchForm } from "./SearchForm";
import { ThemeToggle } from "./ThemeToggle";

function Logo({ withTagline }: { withTagline?: boolean }) {
  return (
    <Link href="/" className="logo" aria-label={`${SITE_NAME} – Trang chủ`}>
      <HangerIcon size={36} strokeWidth={2} />
      <span>
        <span className="logo-text">{SITE_NAME}</span>
        {withTagline && <span className="logo-tagline">{SITE_TAGLINE}</span>}
      </span>
    </Link>
  );
}

/**
 * Header theo thiết bị (mục 9.2):
 * - Desktop: logo, ô tìm kiếm lớn, danh mục, thông báo, nút Đăng tin.
 * - Tablet: header thu gọn + menu trượt.
 * - Mobile: logo + ô tìm kiếm; điều hướng chính nằm ở thanh dưới đáy.
 */
export async function Header() {
  const [categories, site] = await Promise.all([api.categories().then((c) => c ?? []), api.site()]);
  const postingOpen = site?.postingOpen ?? false;

  return (
    <header className="site-header">
      <div className="container">
        <div className="header-row">
          <details className="drawer only-tablet">
            <summary className="icon-btn" aria-label="Mở menu">
              <MenuIcon />
            </summary>
            <nav className="drawer-panel" aria-label="Danh mục">
              <Logo />
              <h2>Danh mục</h2>
              <ul>
                {categories.map((c) => (
                  <li key={c.slug}>
                    <Link href={categoryPath([c.slug])}>{c.name}</Link>
                  </li>
                ))}
              </ul>
              <h2>Tài khoản</h2>
              <ul>
                <AccountButton variant="drawer" />
                <PostLink postingOpen={postingOpen} href="/dang-tin" wrap="li">Đăng tin</PostLink>
                <li><Link href="/yeu-thich">Tin đã lưu</Link></li>
                <li><Link href="/thong-bao">Thông báo</Link></li>
              </ul>
            </nav>
          </details>

          <Logo withTagline />

          <div className="search-form-wrap hide-mobile" style={{ flex: 1, minWidth: 0 }}>
            <SearchForm />
          </div>

          <div className="header-actions" style={{ marginLeft: "auto" }}>
            {/* Mobile: nút đổi giao diện nằm ở footer, header chỉ còn logo + chuông (khi đã đăng nhập) + tìm kiếm. */}
            <NotificationBell />
            <span className="hide-mobile" style={{ display: "contents" }}>
              <ThemeToggle />
            </span>
            <Link href="/yeu-thich" className="icon-btn only-desktop" aria-label="Tin đã lưu">
              <HeartIcon />
            </Link>
            <AccountButton variant="header" />
            {/* Tablet/laptop nhỏ không có thanh dưới đáy → nút quan trọng nhất phải nằm trên header (mobile: nút + ở BottomNav). */}
            <PostLink postingOpen={postingOpen} href="/dang-tin" className="btn btn-primary hide-mobile">
              Đăng tin <PlusIcon size={18} />
            </PostLink>
          </div>
        </div>

        <div className="mobile-search only-mobile">
          <SearchForm placeholder="Tìm váy, áo, size…" id="q-mobile" />
        </div>

        <HeaderCategories categories={categories.map((c) => ({ slug: c.slug, name: c.name }))} links={site?.headerMenu ?? []} />
      </div>
    </header>
  );
}

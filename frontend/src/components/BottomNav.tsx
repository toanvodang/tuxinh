"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { HeartIcon, HomeIcon, PlusIcon, SearchIcon, UserIcon } from "./Icons";
import { useCanPost } from "./PostLink";

/** Thanh điều hướng dưới đáy cho mobile: Trang chủ, Tìm kiếm, Đăng tin (nổi bật giữa), Yêu thích, Tài khoản (mục 9.2). */
export function BottomNav({ postingOpen }: { postingOpen: boolean }) {
  const path = usePathname();
  const canPost = useCanPost(postingOpen);
  const current = (href: string) => (href === "/" ? path === "/" : path.startsWith(href)) ? "page" : undefined;

  return (
    <nav className="bottom-nav only-mobile" aria-label="Điều hướng chính" style={canPost ? undefined : { gridTemplateColumns: "repeat(4, 1fr)" }}>
      <Link href="/" aria-current={current("/")}>
        <HomeIcon /> <span>Trang chủ</span>
      </Link>
      <Link href="/tim-kiem" aria-current={current("/tim-kiem")}>
        <SearchIcon /> <span>Tìm kiếm</span>
      </Link>
      {canPost && (
        <Link href="/dang-tin" className="post-btn" aria-current={current("/dang-tin")}>
          <span>
            <PlusIcon size={26} strokeWidth={2.4} />
          </span>
          <span>Đăng tin</span>
        </Link>
      )}
      <Link href="/yeu-thich" aria-current={current("/yeu-thich")}>
        <HeartIcon /> <span>Yêu thích</span>
      </Link>
      <Link href="/tai-khoan" aria-current={current("/tai-khoan")}>
        <UserIcon /> <span>Tài khoản</span>
      </Link>
    </nav>
  );
}

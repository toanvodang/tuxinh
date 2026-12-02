"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useRef } from "react";
import { loadMe, logout, useMe } from "@/lib/client";
import { UserIcon } from "./Icons";

/**
 * Nút tài khoản trên header. Header được cache/ISR chung cho mọi người nên không biết ai đang xem:
 * trình duyệt tự hỏi /me (chỉ khi có cờ "đã đăng nhập", khách không tốn request nào).
 * - header (desktop): menu thả xuống Tài khoản / Trang shop / Đăng xuất.
 * - drawer (menu trượt tablet): trả về các <li>.
 */
export function AccountButton({ variant }: { variant: "header" | "drawer" }) {
  const router = useRouter();
  const menu = useRef<HTMLDetailsElement>(null);
  const { status, me } = useMe();

  useEffect(() => {
    loadMe();
  }, []);

  // Đóng menu khi bấm ra ngoài.
  useEffect(() => {
    const close = (e: MouseEvent) => {
      if (menu.current?.open && !menu.current.contains(e.target as Node)) menu.current.open = false;
    };
    document.addEventListener("click", close);
    return () => document.removeEventListener("click", close);
  }, []);

  const signOut = async () => {
    if (menu.current) menu.current.open = false;
    await logout();
    router.push("/");
    router.refresh();
  };
  const closeMenu = () => {
    if (menu.current) menu.current.open = false;
  };

  if (status === "user" && me) {
    if (variant === "drawer") {
      return (
        <>
          <li>
            <Link href="/tai-khoan">Tài khoản ({me.displayName})</Link>
          </li>
          <li>
            <Link href="/tin-cua-toi">Tin của tôi</Link>
          </li>
          <li>
            <Link href={`/shop/${me.username}`}>Trang shop của tôi</Link>
          </li>
          {me.adminRole && (
            <li>
              <Link href="/quan-tri">Quản trị</Link>
            </li>
          )}
          <li>
            <button type="button" className="drawer-link" onClick={signOut}>
              Đăng xuất
            </button>
          </li>
        </>
      );
    }

    return (
      <details className="account-menu only-desktop" ref={menu}>
        <summary className="account-btn" title="Tài khoản">
          <span className="avatar" aria-hidden="true">
            {me.avatarUrl ? (
              // eslint-disable-next-line @next/next/no-img-element -- ảnh 256px đã xử lý sẵn
              <img src={me.avatarUrl} alt="" className="avatar-img" />
            ) : (
              me.displayName.trim().charAt(0).toUpperCase()
            )}
          </span>
          <span>{me.displayName}</span>
        </summary>
        <div className="account-menu-panel">
          <Link href="/tin-cua-toi" onClick={closeMenu}>
            Tin của tôi
          </Link>
          <Link href="/yeu-thich" onClick={closeMenu}>
            Tin đã lưu & shop theo dõi
          </Link>
          <Link href="/tai-khoan" onClick={closeMenu}>
            Tài khoản
          </Link>
          <Link href={`/shop/${me.username}`} onClick={closeMenu}>
            Trang shop của tôi
          </Link>
          {me.adminRole && (
            <Link href="/quan-tri" onClick={closeMenu}>
              Quản trị
            </Link>
          )}
          <button type="button" onClick={signOut}>
            Đăng xuất
          </button>
        </div>
      </details>
    );
  }

  return variant === "header" ? (
    <Link href="/dang-nhap" className="header-login only-desktop">
      <UserIcon size={20} /> Đăng nhập
    </Link>
  ) : (
    <li>
      <Link href="/dang-nhap">Đăng nhập</Link>
    </li>
  );
}

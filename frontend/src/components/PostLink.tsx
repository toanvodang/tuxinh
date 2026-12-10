"use client";

import Link from "next/link";
import type { ComponentProps } from "react";
import { useMe } from "@/lib/client";

/**
 * Ai được đăng tin: mọi người khi `postingOpen` (sàn rao vặt), còn lại chỉ tài khoản quản trị
 * (shop tự bán / nhận ký gửi — cấu hình listing.posting_mode). Backend cũng chặn, đây chỉ là ẩn nút.
 */
export function useCanPost(postingOpen: boolean): boolean {
  const { me } = useMe();
  return postingOpen || Boolean(me?.adminRole);
}

/** Link tới trang đăng tin, ẩn với người không được đăng. Dùng được trong component server (HTML ISR chung cho mọi người). */
export function PostLink({ postingOpen, wrap, ...props }: ComponentProps<typeof Link> & { postingOpen: boolean; wrap?: "li" }) {
  if (!useCanPost(postingOpen)) return null;
  const link = <Link {...props} />;
  return wrap === "li" ? <li>{link}</li> : link;
}

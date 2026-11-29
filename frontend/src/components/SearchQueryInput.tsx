"use client";

import { usePathname, useSearchParams } from "next/navigation";
import type { InputHTMLAttributes } from "react";

export type SearchInputProps = InputHTMLAttributes<HTMLInputElement>;

/** Ô tìm kiếm giữ lại từ khoá đang tìm (trang /tim-kiem) để người dùng sửa tiếp, không phải gõ lại từ đầu. */
export function SearchQueryInput(props: SearchInputProps) {
  const pathname = usePathname();
  const q = useSearchParams().get("q") ?? "";
  const value = pathname === "/tim-kiem" ? q : "";
  // key: đổi từ khoá (điều hướng phía client) thì nạp lại giá trị mặc định mới.
  return <input key={value} defaultValue={value} {...props} />;
}

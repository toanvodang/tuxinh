"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { categoryPath } from "@/lib/site";

/**
 * Hàng danh mục trên header desktop. Tách thành component client vì header nằm trong layout,
 * server không biết đang ở trang nào → cần usePathname để làm nổi danh mục đang xem (cả khi đang ở danh mục con).
 */
export function HeaderCategories({
  categories,
  links = [],
}: {
  categories: { slug: string; name: string }[];
  /** Link phụ do biên tập thêm (menu header, mục 7.2). */
  links?: { label: string; url: string }[];
}) {
  const path = usePathname();

  return (
    <nav className="header-cats only-desktop" aria-label="Danh mục">
      {categories.map((c) => {
        const href = categoryPath([c.slug]);
        const active = path === href || path.startsWith(`${href}/`);
        return (
          <Link key={c.slug} href={href} className="chip" aria-current={active ? "page" : undefined}>
            {c.name}
          </Link>
        );
      })}
      {links.map((l) =>
        l.url.startsWith("/") ? (
          <Link key={l.url + l.label} href={l.url} className="chip" aria-current={path === l.url ? "page" : undefined}>
            {l.label}
          </Link>
        ) : (
          <a key={l.url + l.label} href={l.url} className="chip" rel="noopener noreferrer" target="_blank">
            {l.label}
          </a>
        ),
      )}
    </nav>
  );
}

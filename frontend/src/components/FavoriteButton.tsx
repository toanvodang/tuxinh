"use client";

import { usePathname, useRouter } from "next/navigation";
import { useState } from "react";
import { track } from "@/lib/analytics";
import { ApiError } from "@/lib/client";
import { toggleFavorite, useEngagement } from "@/lib/engagement";
import { loginUrl } from "@/lib/loginReason";
import { HeartIcon } from "./Icons";

/**
 * Lưu tin (mục 6.5). Trang tin/danh sách dùng chung cache nên trạng thái "đã lưu" lấy ở trình duyệt.
 * Khách bấm → sang đăng nhập rồi quay lại đúng trang.
 * - card: nút tròn góc ảnh thẻ tin.
 * - icon: nút tròn đè trên ảnh trang chi tiết (mobile).
 * - detail: dòng "Lưu tin (n)" trên trang chi tiết; n cập nhật theo kết quả API.
 */
export function FavoriteButton({
  seq,
  title,
  variant,
  initialCount = 0,
}: {
  seq: number;
  title: string;
  variant: "card" | "icon" | "detail";
  initialCount?: number;
}) {
  const router = useRouter();
  const pathname = usePathname();
  const { status, favorites } = useEngagement();
  const [count, setCount] = useState(initialCount);
  const [error, setError] = useState<string | null>(null);
  const saved = favorites.has(seq);

  const click = async () => {
    if (status !== "user") {
      router.push(loginUrl(pathname, "yeu-thich"));
      return;
    }
    setError(null);
    try {
      const res = await toggleFavorite(seq);
      setCount(res.favoriteCount);
      if (!saved) track({ name: "add_to_wishlist", seq });
    } catch (e) {
      setError(e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại.");
    }
  };

  if (variant !== "detail") {
    return (
      <button
        type="button"
        className={`${variant === "card" ? "card-fav" : "icon-btn"}${saved ? " is-saved" : ""}`}
        aria-label={saved ? `Bỏ lưu tin ${title}` : `Lưu tin ${title}`}
        aria-pressed={saved}
        title={error ?? undefined}
        onClick={click}
      >
        <HeartIcon size={variant === "card" ? 20 : 22} fill={saved ? "currentColor" : "none"} />
      </button>
    );
  }

  return (
    <>
      <button type="button" className={saved ? "is-saved" : undefined} aria-pressed={saved} onClick={click}>
        <HeartIcon size={20} fill={saved ? "currentColor" : "none"} /> {saved ? "Đã lưu" : "Lưu tin"} ({count})
      </button>
      {error && (
        <span className="form-message" role="alert">
          {error}
        </span>
      )}
    </>
  );
}

/** Ẩn thẻ tin của người đã bị chặn (mục 6.6). Khách / chưa tải xong: hiện bình thường. */
export function HideIfBlocked({ sellerId, children }: { sellerId: string; children: React.ReactNode }) {
  const { blockedIds } = useEngagement();
  return blockedIds.has(sellerId) ? null : children;
}

"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { ApiError, apiFetch, useMe } from "@/lib/client";
import { setBlocked, useEngagement } from "@/lib/engagement";
import type { SellerRelation } from "@/lib/types";
import { loginUrl } from "@/lib/loginReason";

/**
 * Theo dõi / chặn người bán (mục 6.5, 6.6). Trang shop và trang tin dùng chung cache nên quan hệ
 * với người đang xem được hỏi riêng ở trình duyệt (chỉ khi đã đăng nhập).
 * - follow: nút "Theo dõi" (thẻ người bán trên trang tin).
 * - shop: nút Theo dõi + số người theo dõi + Chặn / Bỏ chặn (trang shop).
 */
export function SellerActions({ username, variant }: { username: string; variant: "follow" | "shop" }) {
  const router = useRouter();
  const pathname = usePathname();
  const { status } = useEngagement();
  const { me } = useMe();
  const [relation, setRelation] = useState<SellerRelation | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const isSelf = me?.username === username;

  useEffect(() => {
    if (status !== "user" || isSelf) return;
    apiFetch<SellerRelation>(`/sellers/${encodeURIComponent(username)}/relation`)
      .then(setRelation)
      .catch(() => undefined);
  }, [status, username, isSelf]);

  if (isSelf) return null;

  const run = async (path: "follow" | "block", method: "PUT" | "DELETE") => {
    if (status !== "user") {
      router.push(loginUrl(pathname, path === "block" ? "chan" : "theo-doi"));
      return;
    }
    if (path === "block" && method === "PUT" && !confirm("Chặn người này? Bạn sẽ không thấy tin của họ và hai bên không xem được số điện thoại của nhau.")) {
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const next = await apiFetch<SellerRelation>(`/sellers/${encodeURIComponent(username)}/${path}`, { method });
      setRelation(next);
      if (path === "block") setBlocked({ id: next.userId, username }, next.blocked);
    } catch (e) {
      setError(e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại.");
    } finally {
      setBusy(false);
    }
  };

  const following = relation?.following ?? false;
  const blocked = relation?.blocked ?? false;
  const followButton = !blocked && (
    <button
      type="button"
      className={`btn ${following ? "btn-outline" : "btn-primary"}`}
      aria-pressed={following}
      disabled={busy}
      onClick={() => run("follow", following ? "DELETE" : "PUT")}
    >
      {following ? "Đang theo dõi" : "+ Theo dõi"}
    </button>
  );

  if (variant === "follow") {
    return (
      <>
        {followButton}
        {error && (
          <span className="form-message" role="alert">
            {error}
          </span>
        )}
      </>
    );
  }

  return (
    <div className="seller-actions">
      {followButton}
      {relation && relation.followerCount > 0 && <span className="muted">{relation.followerCount} người theo dõi</span>}
      <button type="button" className="link-like" disabled={busy} onClick={() => run("block", blocked ? "DELETE" : "PUT")}>
        {blocked ? "Bỏ chặn" : "Chặn người này"}
      </button>
      {blocked && <p className="muted" style={{ flexBasis: "100%", margin: 0 }}>Bạn đã chặn người này: tin của họ không hiện trong danh sách của bạn.</p>}
      {error && (
        <p className="form-message" role="alert" style={{ flexBasis: "100%" }}>
          {error}
        </p>
      )}
    </div>
  );
}

/** Trang tin của người bán bạn đã chặn: nói rõ thay vì hiện như bình thường (người dùng tự mở link). */
export function BlockedSellerNotice({ username }: { username: string }) {
  const { blockedUsernames } = useEngagement();
  if (!blockedUsernames.has(username)) return null;
  return (
    <p className="status-banner">
      Bạn đã chặn người bán này nên không liên hệ được qua Tủ Xinh. <Link href={`/shop/${username}`}>Bỏ chặn ở trang shop</Link>
    </p>
  );
}

"use client";

import { useState } from "react";
import { track } from "@/lib/analytics";
import { parseListingSeq, withUtm } from "@/lib/site";
import { ShareIcon } from "./Icons";

/**
 * Chia sẻ (mục 5.3, 8): dùng bảng chia sẻ của điện thoại nếu có (Zalo, Facebook, Messenger...),
 * không có thì sao chép link. Link luôn gắn UTM để đo lượt truy cập người bán mang về.
 */
export function ShareButton({ url, title, variant = "link" }: { url: string; title: string; variant?: "link" | "icon" }) {
  const [copied, setCopied] = useState(false);

  const share = async () => {
    const seq = parseListingSeq(new URL(url).pathname.split("/").pop() ?? "") ?? undefined;
    try {
      if (navigator.share) {
        await navigator.share({ title, url: withUtm(url, "facebook") });
        track({ name: "share", seq, method: "native" });
        return;
      }
      await navigator.clipboard.writeText(withUtm(url, "copy"));
      track({ name: "share", seq, method: "copy" });
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    } catch {
      // Người dùng huỷ bảng chia sẻ: bỏ qua.
    }
  };

  if (variant === "icon") {
    return (
      <button type="button" className="icon-btn" onClick={share} aria-label="Chia sẻ">
        <ShareIcon />
      </button>
    );
  }

  return (
    <button type="button" onClick={share}>
      <ShareIcon size={20} /> {copied ? "Đã sao chép link" : "Chia sẻ"}
    </button>
  );
}

import Link from "next/link";
import { CONSIGN_PATH } from "@/lib/site";

/** Khi chỉ shop đăng tin (listing.posting_mode = "staff"): người dùng thường thấy lời mời ký gửi thay cho form đăng tin. */
export function PostingClosedNote({ compact = false }: { compact?: boolean }) {
  return (
    <div className="form-message" style={compact ? undefined : { margin: "48px 0" }}>
      <p>
        <strong>Tủ Xinh hiện chỉ đăng bán đồ của shop.</strong> Bạn có đồ muốn bán? Gửi đồ cho Tủ Xinh ký gửi, shop sẽ chụp ảnh và đăng
        bán giúp bạn.
      </p>
      <p>
        <Link href={CONSIGN_PATH}>Xem chính sách ký gửi</Link>
      </p>
    </div>
  );
}

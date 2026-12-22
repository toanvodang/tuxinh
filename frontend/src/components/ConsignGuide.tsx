import { ChatIcon } from "./Icons";

/** Lời mời + nút Zalo ở đầu từng trang CMS (nội dung CMS chỉ là chữ, không gắn được nút). */
const ZALO_GUIDES = {
  consign: {
    label: "Liên hệ gửi đồ",
    text: "Muốn gửi đồ ký gửi? Nhắn Zalo cho Tủ Xinh, shop sẽ hướng dẫn bạn.",
    button: "Liên hệ gửi đồ qua Zalo",
  },
  support: {
    label: "Liên hệ hỗ trợ",
    text: "Cần hỗ trợ? Nhắn Zalo cho Tủ Xinh, shop sẽ trả lời bạn sớm nhất.",
    button: "Nhắn Zalo cho shop",
  },
} as const;

export type ZaloGuideKind = keyof typeof ZALO_GUIDES;

/**
 * Lời mời ngắn + nút mở Zalo của shop (trang Chính sách ký gửi, trang Hỗ trợ).
 * Zalo lấy từ cấu hình shop.zalo (trang quản trị → Cấu hình); chưa cấu hình thì không hiện gì.
 */
export function ConsignGuide({ zaloUrl, kind = "consign" }: { zaloUrl: string | null; kind?: ZaloGuideKind }) {
  if (!zaloUrl) return null;
  const guide = ZALO_GUIDES[kind];
  return (
    <aside className="consign-guide" aria-label={guide.label}>
      <p>{guide.text}</p>
      <a href={zaloUrl} className="btn btn-primary" target="_blank" rel="noopener noreferrer">
        <ChatIcon size={20} /> {guide.button}
      </a>
    </aside>
  );
}

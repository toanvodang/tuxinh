import { ChatIcon } from "./Icons";

/**
 * Đầu trang Chính sách ký gửi: một lời mời ngắn + nút mở Zalo của shop — shop hướng dẫn khách gửi đồ qua chat.
 * Zalo lấy từ cấu hình shop.zalo (trang quản trị → Cấu hình); chưa cấu hình thì không hiện gì.
 */
export function ConsignGuide({ zaloUrl }: { zaloUrl: string | null }) {
  if (!zaloUrl) return null;
  return (
    <aside className="consign-guide" aria-label="Liên hệ gửi đồ">
      <p>Muốn gửi đồ ký gửi? Nhắn Zalo cho Tủ Xinh, shop sẽ hướng dẫn bạn.</p>
      <a href={zaloUrl} className="btn btn-primary" target="_blank" rel="noopener noreferrer">
        <ChatIcon size={20} /> Liên hệ gửi đồ qua Zalo
      </a>
    </aside>
  );
}

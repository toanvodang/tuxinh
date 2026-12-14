import { ChatIcon } from "./Icons";

/**
 * Khung "Cách gửi đồ" ở đầu trang Chính sách ký gửi: khách đọc xong biết ngay phải làm gì, không phải tìm trong mục 2.
 * Nút Zalo lấy từ cấu hình shop.zalo (trang quản trị → Cấu hình); chưa cấu hình thì chỉ hiện các bước.
 * variant "end": lời nhắc ngắn cuối trang cho người đọc hết chính sách.
 */
export function ConsignGuide({ zaloUrl, variant = "start" }: { zaloUrl: string | null; variant?: "start" | "end" }) {
  const button = zaloUrl && (
    <a href={zaloUrl} className="btn btn-primary" target="_blank" rel="noopener noreferrer">
      <ChatIcon size={20} /> Nhắn Zalo gửi ảnh đồ
    </a>
  );

  if (variant === "end") {
    if (!button) return null;
    return (
      <aside className="consign-guide consign-guide-end" aria-label="Gửi đồ ký gửi">
        <p>Sẵn sàng gửi đồ? Chụp ảnh từng món rồi nhắn cho Tủ Xinh nhé.</p>
        {button}
      </aside>
    );
  }

  return (
    <section className="consign-guide" aria-labelledby="consign-guide-title">
      <h2 id="consign-guide-title">Cách gửi đồ cho Tủ Xinh</h2>
      <ol>
        <li>
          <strong>Chụp ảnh từng món</strong> (mặt trước, mặt sau, tem mác, chỗ lỗi nếu có) và gửi qua Zalo, kèm size.
        </li>
        <li>
          <strong>Shop trả lời</strong> món nào nhận và giá bán đề xuất.
        </li>
        <li>
          <strong>Gửi đồ tới shop</strong>: shop kiểm tra rồi lập biên nhận ký gửi.
        </li>
        <li>
          <strong>Shop chụp ảnh, đăng bán</strong> và chuyển tiền cho bạn khi bán được.
        </li>
      </ol>
      {button}
      <p className="muted small">Phí, thời hạn và cách nhận lại đồ: xem chi tiết bên dưới.</p>
    </section>
  );
}

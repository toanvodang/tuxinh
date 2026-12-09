/**
 * Lý do người dùng bị đưa sang trang đăng nhập/đăng ký — hiện thành dòng giải thích phía trên form
 * để họ biết vì sao phải đăng nhập. Giá trị là vế "để ..." dùng chung cho cả hai trang:
 * "Đăng nhập để ..." / "Tạo tài khoản để ...".
 */
const REASONS = {
  "dang-tin": "để đăng tin bán đồ",
  "sua-tin": "để sửa tin của bạn",
  "tin-cua-toi": "để quản lý tin đã đăng",
  "yeu-thich": "để lưu tin yêu thích và xem lại trên mọi thiết bị",
  "luu-tim-kiem": "để lưu tìm kiếm và nhận thông báo khi có tin mới phù hợp",
  "lien-he": "để xem số điện thoại và liên hệ người bán",
  "theo-doi": "để theo dõi shop và nhận thông báo khi shop đăng tin mới",
  "chan": "để chặn người dùng này",
  "bao-cao": "để báo cáo tin vi phạm",
  "thong-bao": "để xem thông báo của bạn",
  "tai-khoan": "để vào trang tài khoản",
  "quan-tri": "bằng tài khoản quản trị để tiếp tục",
} as const;

export type LoginReason = keyof typeof REASONS;

/** Lý do hợp lệ hay không; giá trị lạ (tự gõ/sửa URL) thì bỏ qua. */
export function isLoginReason(value: string | null | undefined): value is LoginReason {
  return !!value && Object.prototype.hasOwnProperty.call(REASONS, value);
}

/** Câu giải thích cho trang đăng nhập hoặc đăng ký; null nếu không có lý do (hoặc trang đăng ký với lý do quản trị). */
export function reasonText(page: "login" | "register", value: string | null | undefined): string | null {
  if (!isLoginReason(value)) return null;
  if (page === "register" && value === "quan-tri") return null;
  return `${page === "login" ? "Đăng nhập" : "Tạo tài khoản miễn phí"} ${REASONS[value]}.`;
}

/** Đường dẫn sang trang đăng nhập (hoặc đăng ký), quay lại `next` sau khi xong. */
export function authUrl(page: "/dang-nhap" | "/dang-ky", next: string, reason?: string | null): string {
  const p = new URLSearchParams();
  if (next && next !== "/") p.set("next", next);
  if (isLoginReason(reason)) p.set("ly-do", reason);
  return p.size ? `${page}?${p}` : page;
}

export const loginUrl = (next: string, reason?: LoginReason) => authUrl("/dang-nhap", next, reason);

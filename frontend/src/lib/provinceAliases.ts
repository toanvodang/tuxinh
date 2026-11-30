/**
 * Tên gọi khác của 34 tỉnh/thành (khoá = mã tỉnh trong DB), để ô Khu vực tìm được theo cách người dùng quen gõ:
 * - Tên tỉnh cũ trước sáp nhập 07/2025 (Nghị quyết 202/2025/QH15): "Bình Dương", "Vũng Tàu" → TP. Hồ Chí Minh…
 * - Tên quen miệng / viết tắt: "Sài Gòn", "SG", "HN".
 * - Thành phố du lịch hay được gõ thay tên tỉnh: "Đà Lạt", "Nha Trang", "Phú Quốc"…
 * Khi nhập danh mục hành chính chính thức (mốc ngoài code), nên chuyển bảng này vào DB cùng với tỉnh.
 */
export const PROVINCE_ALIASES: Record<string, string[]> = {
  "ha-noi": ["HN", "Hanoi"],
  "tp-ho-chi-minh": ["Sài Gòn", "Saigon", "SG", "HCM", "Hồ Chí Minh", "Bình Dương", "Thủ Dầu Một", "Bà Rịa - Vũng Tàu", "Vũng Tàu", "Bà Rịa", "Thủ Đức"],
  "hai-phong": ["HP", "Hải Dương"],
  "da-nang": ["ĐN", "Quảng Nam", "Hội An", "Tam Kỳ"],
  "hue": ["Thừa Thiên Huế", "Thừa Thiên - Huế"],
  "can-tho": ["Sóc Trăng", "Hậu Giang", "Vị Thanh"],
  "an-giang": ["Kiên Giang", "Phú Quốc", "Rạch Giá", "Long Xuyên", "Châu Đốc"],
  "bac-ninh": ["Bắc Giang"],
  "ca-mau": ["Bạc Liêu"],
  "dak-lak": ["Phú Yên", "Tuy Hòa", "Buôn Ma Thuột", "Buôn Mê Thuột"],
  "dong-nai": ["Bình Phước", "Biên Hòa", "Đồng Xoài"],
  "dong-thap": ["Tiền Giang", "Mỹ Tho", "Cao Lãnh"],
  "gia-lai": ["Bình Định", "Quy Nhơn", "Pleiku"],
  "hung-yen": ["Thái Bình"],
  "khanh-hoa": ["Ninh Thuận", "Nha Trang", "Phan Rang", "Cam Ranh"],
  "lam-dong": ["Đắk Nông", "Đăk Nông", "Bình Thuận", "Đà Lạt", "Phan Thiết", "Mũi Né", "Bảo Lộc"],
  "lao-cai": ["Yên Bái", "Sa Pa", "Sapa"],
  "nghe-an": ["Vinh"],
  "ninh-binh": ["Hà Nam", "Nam Định", "Phủ Lý"],
  "phu-tho": ["Vĩnh Phúc", "Hòa Bình", "Việt Trì", "Vĩnh Yên"],
  "quang-ngai": ["Kon Tum"],
  "quang-ninh": ["Hạ Long", "Móng Cái"],
  "quang-tri": ["Quảng Bình", "Đồng Hới"],
  "tay-ninh": ["Long An", "Tân An"],
  "thai-nguyen": ["Bắc Kạn", "Bắc Cạn"],
  "tuyen-quang": ["Hà Giang"],
  "vinh-long": ["Bến Tre", "Trà Vinh"],
};

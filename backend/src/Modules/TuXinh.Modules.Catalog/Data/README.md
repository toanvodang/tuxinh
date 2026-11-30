# Dữ liệu đơn vị hành chính

`wards.csv` — 3.321 phường/xã/đặc khu (2.599 xã, 709 phường, 13 đặc khu), 34 tỉnh/thành, kèm toạ độ tâm.
Nhúng vào DLL; `CatalogSeeder` đồng bộ lúc khởi động: thêm mã còn thiếu, cập nhật tên/toạ độ nếu file đổi, giữ nguyên slug, không xoá.

| Cột | Ý nghĩa |
|---|---|
| `code` | Mã phường/xã chính thức 5 số — cũng là khoá `catalog.wards.code` mà tin đăng lưu |
| `province` | Mã tỉnh nội bộ (`ha-noi`, `tp-ho-chi-minh`…), khớp `catalog.provinces.code`; mã chính thức ở `catalog.provinces.official_code` |
| `lat`, `lng` | Toạ độ tâm (WGS84) — tin đăng dùng toạ độ này, không lưu vị trí thật người bán |
| `name` | Tên đầy đủ kèm "Phường"/"Xã"/"Đặc khu" (để cột cuối) |

## Nguồn (khách gửi 30/11/2026)

1. **Chính:** `phuong_xa_VN_2026.csv` (bộ "đơn vị hành chính VN 2026": mã, tên, loại, tên tiếng Anh, mã bưu chính, mã tỉnh mới, lat/lng).
2. **Đối chiếu:** script SQL `Cat_Village` của HRM. Cùng 3.321 đơn vị, nhưng là bản 07/2025 (687 phường), dùng mã tỉnh cũ cho 7 tỉnh
   và có lỗi gõ (`la Chim` thay `Ia Chim`, `u Minh Thượng`, `Chiến Đàn`, `Long Hưu`…).

Khác nhau giữa 2 nguồn và cách xử lý:

- 22 đơn vị xã → phường (12 Bắc Ninh, 10 Đồng Nai): theo nguồn chính (mới hơn).
- Xã Ba Chẽ (Quảng Ninh): HRM ghi `06978`, nguồn chính `06970` → theo nguồn chính.
- Cách bỏ dấu: nguồn chính dùng kiểu cũ (`Hoà`, `Thuỷ`) → quy về kiểu mới (`Hòa`, `Thủy`) cho khớp tên tỉnh trên web
  và khớp HRM (189 tên). Tìm kiếm bỏ dấu nên không ảnh hưởng.
- Dấu nháy cong `’` → `'` (`Cư M'gar`); viết hoa chữ đầu (`xã Bắc Sơn`).
- Sửa tay lỗi của nguồn chính: `Phố Bảng` → **Phó Bảng** (Tuyên Quang); `Avương` → **A Vương** (Đà Nẵng).

Chưa dùng (có trong nguồn, chưa cần): tên tiếng Anh, mã bưu chính (để dành cho giao hàng/thanh toán), toạ độ tâm tỉnh
(là tâm hình học — tâm tỉnh trên web vẫn dùng trung tâm hành chính, sát nơi đông dân hơn).

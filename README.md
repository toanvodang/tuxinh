# Tủ Xinh — chợ pass đồ thời trang nữ

Web rao vặt thời trang nữ đã qua sử dụng, giai đoạn 1 (miễn phí toàn bộ). Yêu cầu chi tiết: tài liệu "Yêu cầu chức năng Giai đoạn 1".

| Phần | Công nghệ |
|---|---|
| Frontend | Next.js 16 (App Router) + TypeScript, render từ server (SSR/ISR) |
| Backend | ASP.NET Core (.NET 10), modular monolith, API `/api/v1` + OpenAPI |
| Database | PostgreSQL 17 + PostGIS, `pg_trgm`, `unaccent` (EF Core + Npgsql) |
| Job nền | Hangfire, lưu trong chính PostgreSQL (không cần Redis) |
| Log / lỗi | Serilog (console + file xoay vòng), Sentry (bật khi có DSN) |
| Ảnh | Cloudflare R2 (API S3) — kho S3 cho máy dev chọn ở mốc 4 (MinIO đã ngừng phát hành image miễn phí) |
| CDN / WAF | Cloudflare |
| CI | GitHub Actions (`.github/workflows/ci.yml`) |

## Chạy trên máy

Cần: .NET SDK 10, Node 22 (tối thiểu 20.9), Docker Desktop.

```bash
docker compose up -d                                  # PostgreSQL+PostGIS, SeaweedFS (kho ảnh S3), Mailpit
cd backend && dotnet run --project src/TuXinh.Api     # http://localhost:5080 — tự migrate + seed dữ liệu mẫu
cd frontend && npm install && npm run dev             # http://localhost:3000
```

- Tài liệu API (dev): http://localhost:5080/scalar
- Bảng theo dõi job Hangfire (dev): http://localhost:5080/jobs
- Email gửi đi (dev): http://localhost:8025
- Kho ảnh (dev, SeaweedFS): http://localhost:8333/tuxinh-images/... — bucket tự tạo lúc API khởi động

- Mở web bằng **http://localhost:3000** (không dùng 127.0.0.1): cookie đăng nhập do API `localhost:5080` đặt chỉ được gửi khi web cũng là `localhost`.
- Tài khoản mẫu: email `shop-thao-vy@example.com` (5 người bán còn lại tương tự, xem `UsersDemoSeeder`), mật khẩu `tuxinh123`.

Dữ liệu mẫu (6 người bán, ~24 tin) chỉ được seed ở môi trường Development. 34 tỉnh/thành và 3.321 phường/xã chính thức được nạp ở mọi môi trường.

## Cấu trúc

```
backend/
  src/TuXinh.SharedKernel/     IModule, Entity + domain event, bỏ dấu tiếng Việt, con trỏ keyset, interface lưu file
  src/TuXinh.Persistence/      AppDbContext dùng chung, outbox + job phát sự kiện, cấu hình hệ thống, migration
  src/Modules/
    TuXinh.Modules.Catalog/    danh mục 3 cấp, thuộc tính động, 34 tỉnh/thành → phường/xã
    TuXinh.Modules.Users/      tài khoản: đăng ký/đăng nhập, phiên, hồ sơ, nhật ký, đồng ý điều khoản
    TuXinh.Modules.Listings/   tin đăng, tìm kiếm, HOT hôm nay, lượt xem, job hết hạn
  src/TuXinh.Api/              host: bảo mật, rate limit, log, health check, Hangfire
frontend/
  src/app/                     trang: /, /c/[...slug], /tim-kiem, /tin/[slug], sitemap, robots
  src/components/              header 3 kiểu màn hình, thẻ tin, bộ lọc, gallery, chế độ sáng/tối
  src/lib/                     client API (server-only), định dạng, URL
```

### Quy tắc module (để thêm Orders / Payments / Promotion / Chat mà không sửa lõi)

- Mỗi module là một project, cài `IModule`, có schema DB riêng (`catalog`, `users`, `listings`...).
- Module chỉ dùng kiểu trong namespace `Contracts` của module khác (vd `ICatalogReader`, `ISellerDirectory`), không đụng entity của nhau.
- Sự kiện giữa module đi qua **outbox** (ghi cùng transaction, Hangfire phát đi) — vd `ListingSold` cho module Orders sau này.
- Chỗ cắm sẵn: `IPromotedListingsProvider` (tin VIP/ghim trả phí), `IListingSearch` (đổi sang Meilisearch), `IFileStorage` (R2/S3).
- Thêm module: tạo project, cài `IModule`, thêm vào mảng `modules` trong `Program.cs`, tạo migration.

### Migration

```bash
cd backend
dotnet tool restore
dotnet ef migrations add <TenMigration> --project src/TuXinh.Persistence --startup-project src/TuXinh.Api --output-dir Migrations
```

CI báo lỗi nếu đổi model mà quên tạo migration.

## Hiệu năng

- Trang chủ cache 60 giây (ISR) + `Cache-Control` cho Cloudflare; trang chi tiết tin ISR 60 giây.
- Danh sách phân trang **keyset** (không OFFSET), index một phần chỉ chứa tin đang hiển thị.
- Lọc thuộc tính bằng JSONB `@>` + GIN `jsonb_path_ops`; từ khoá bằng cột đã bỏ dấu + trigram; bán kính bằng PostGIS `ST_DWithin` + GiST.
- Danh mục / tỉnh thành nạp vào `HybridCache` (RAM). Chạy nhiều server: thêm Redis làm tầng 2, không sửa code.
- Ảnh resize sẵn 3 cỡ WebP lúc upload, phục vụ qua CDN, `srcset` + lazy load; font tự host (`next/font`).

## Bảo mật

- Security header ở cả API và web (CSP, HSTS, `X-Frame-Options`, `nosniff`, `Referrer-Policy`, `Permissions-Policy`).
- Rate limit: chung 300/phút/IP, ghi sự kiện 60/phút/IP, đăng nhập 30/phút/IP, đăng ký / quên mật khẩu / đổi mật khẩu 10/phút/IP,
  xem SĐT người bán 30/phút (theo tài khoản nếu đã đăng nhập, theo IP nếu là khách), email quên mật khẩu tối đa 3/giờ/tài khoản.
  Không siết đăng nhập theo IP quá chặt vì nhà mạng di động cho nhiều thuê bao dùng chung 1 IP; dò mật khẩu đã bị chặn bằng khoá theo tài khoản.
- IP thật chỉ lấy từ proxy đã khai báo (`ReverseProxy:KnownProxies`) — tránh giả `X-Forwarded-For` để lách rate limit.
- Truy vấn SQL viết tay đều dùng tham số; mô tả tin là chữ thuần (React tự escape); JSON-LD escape `<`.
- Lỗi trả ProblemDetails, không lộ stack trace; log không ghi body, mật khẩu, token, số điện thoại.
- SĐT người bán không nằm trong dữ liệu/HTML trang chi tiết (được cache công khai): bấm Gọi/Zalo mới lấy qua `POST /api/v1/listings/{seq}/contact` — không cache, giới hạn 30 lần/phút theo tài khoản hoặc IP, ghi log, đếm lượt liên hệ cho "HOT hôm nay".
  Giai đoạn 1 khách chưa đăng nhập vẫn xem được; giai đoạn 2 bắt đăng nhập bằng cấu hình `contact.require_login = true` (bảng `platform.settings`), không phải sửa code.
- Không lưu vị trí thật người bán: tin dùng tâm phường/xã, khoảng cách làm tròn.
- Đăng nhập (mục 6.1): JWT 15 phút + refresh token xoay vòng (DB chỉ lưu SHA-256; dùng lại token cũ quá 30 giây = bị đánh cắp → thu hồi phiên).
  Web giữ token trong cookie `HttpOnly; SameSite=Lax` (refresh token chỉ gửi tới `/api/v1/auth`); app mobile gửi header `X-Auth-Mode: token` để nhận token trong body.
  Request ghi có cookie phải kèm header `X-Requested-With` (chống CSRF). Sai mật khẩu 5 lần → khoá 15 phút. Mật khẩu PBKDF2 (ASP.NET Core Identity).
  Đăng xuất từ xa / đổi mật khẩu có hiệu lực ngay (kiểm phiên mỗi request, nhớ 30 giây). Facebook/Zalo theo OAuth code + PKCE, state trong cookie mã hoá 10 phút;
  chỉ tự gắn Facebook vào tài khoản có sẵn khi email tài khoản đó đã xác thực.
- Ảnh tải lên (mục 4.2): trình duyệt thu nhỏ còn ≤ 2000 px trước khi gửi; server (libvips) xoay theo EXIF rồi encode lại từ điểm ảnh
  → mọi EXIF/GPS bị bỏ, 3 cỡ WebP (300/800/1200 px), chặn file không phải ảnh / "bom ảnh" > 50 MP, xử lý tối đa N/2 ảnh cùng lúc.
  Key ảnh không bao giờ bị ghi đè nên cache CDN vĩnh viễn. Ảnh tải lên mà không đăng sau 3 ngày bị job dọn.
- Đăng tin: kiểm tra lại mọi trường ở server (thuộc tính đúng danh mục, giá trị trong danh sách), chặn tin trùng (tiêu đề gần giống
  bằng trigram, hoặc ảnh gần trùng bằng dHash), giới hạn tin/ngày theo mức tài khoản, mức xác thực tối thiểu, captcha Turnstile (nếu cấu hình),
  bằng chứng cam kết (IP, trình duyệt, phiên bản) và lịch sử mọi phiên bản tin (mục 4.5, 4.6).
- Nhật ký tài khoản (đăng nhập, đổi thông tin cũ → mới, thiết bị) và bằng chứng đồng ý điều khoản theo phiên bản (mục 6.7, 6.8).
- Bí mật chỉ đặt trong biến môi trường (`.env`, không commit). Mẫu: `.env.example`.
- CI quét lỗ hổng gói NuGet và npm.

## SEO

- URL tin ổn định `/tin/{slug}-{seq}`; đổi tiêu đề → chuyển hướng 308 về slug mới. Tin không tồn tại trả 404 thật.
- Open Graph, JSON-LD `Product` + `BreadcrumbList` + `WebSite` (ô tìm kiếm), `sitemap.xml`, `robots.txt`.
- Trang lọc phụ và trang tìm kiếm: `noindex, follow` + canonical về trang danh mục.
- Tin đã bán vẫn giữ trang (nhãn "Đã bán" + tin tương tự).

## Triển khai

Server test (staging) tự deploy khi push lên `main`: xem hướng dẫn cài đặt trong [deploy/README.md](deploy/README.md).

Production (dự kiến):

- 1 VPS Linux (Ubuntu 24.04), Docker Compose: web (Next standalone) + api + PostgreSQL; Cloudflare đứng trước, chỉ nhận traffic từ Cloudflare.
- Backup PostgreSQL hằng ngày lên R2 (bắt buộc vì DB nằm chung máy).
- Biến môi trường production: xem `.env.example`. Khi chạy nhiều instance API: tắt `Database:MigrateOnStartup`, chạy migration trong bước deploy.

## Tiến độ

| Mốc | Nội dung | Trạng thái |
|---|---|---|
| 1 | Khung dự án, DB, design token, trang chủ / danh sách / chi tiết, dữ liệu mẫu | **Xong, đã chạy thử với PostgreSQL thật** (chưa thử trên trình duyệt thật) |
| 2 | Bộ lọc đầy đủ (đếm kết quả trước khi áp dụng), gợi ý từ khoá, chịu lỗi gõ, lưu tìm kiếm | Chưa làm |
| 3 | Đăng ký/đăng nhập (email, Facebook, Zalo), JWT + refresh token, hồ sơ, trang người bán, đồng ý điều khoản | **Xong phần code**, đã thử API bằng curl với PostgreSQL + Mailpit thật; chưa thử trên trình duyệt thật, Facebook/Zalo chưa thử (cần App ID). Chưa làm: ảnh đại diện (mốc 4), OTP SĐT, xuất/xoá dữ liệu cá nhân |
| 4 | Đăng tin, xử lý ảnh, chặn tin trùng, giới hạn tin/ngày, làm mới tin | **Xong phần code**, API đã thử bằng curl với PostgreSQL + SeaweedFS thật; giao diện chưa thử trên trình duyệt thật. Chưa làm: email nhắc trước 3 ngày hết hạn (gộp vào email mốc 6), bật/tắt logo mờ trên trang quản trị (mốc 5, hiện chỉnh trong bảng `platform.settings`) |
| 5 | Quản trị: duyệt tin, từ khoá cấm, báo cáo, nhật ký, cấu hình, 2FA, văn bản pháp lý | Chưa làm |
| 6 | Yêu thích, theo dõi, thông báo, email gộp, chặn người dùng, dashboard, GA4 | Chưa làm |

### Việc ngoài code

- ~~Nhập phường/xã chính thức~~: đã có 3.321 đơn vị kèm toạ độ tâm (xem `backend/src/Modules/TuXinh.Modules.Catalog/Data/README.md`).
- Đăng ký website sàn giao dịch TMĐT với Bộ Công Thương; luật sư soạn Điều khoản, Quy chế, Chính sách bảo mật, thời hạn lưu dữ liệu.
- Tài khoản: Cloudflare (R2, Turnstile), Facebook/Zalo app, nhà cung cấp OTP, dịch vụ gửi email, Sentry.

# Chuyển lên tuxinh.vn (trang thật), giữ nguyên sản phẩm đang có

Soạn 20/12/2026. Làm trên **máy cá nhân** (máy có SSH key vào VPS), trong thư mục repo sau khi `git pull`.

Tình hình lúc soạn:

- VPS `14.225.253.115` đang chạy staging (`staging.tuxinh.vn`, `api-staging.tuxinh.vn`). Từ 19/12 shop đăng hàng thật trên staging.
- Ảnh nằm ở bucket R2 `tuxinh-images`, tên miền `img.tuxinh.vn`.
- `tuxinh.vn`, `www.tuxinh.vn`, `api.tuxinh.vn` chưa có bản ghi DNS.

Cách làm: dựng production theo [README.md](README.md#production), **dùng chung bucket ảnh** với staging và **chép database staging sang**.
Kết quả: tin, ảnh, tài khoản, cấu hình shop có đủ trên `tuxinh.vn`. Người dùng phải đăng nhập lại (khoá JWT mới).

## 1. Cloudflare DNS (tên miền tuxinh.vn)

Bản ghi A, **DNS only** (đám mây xám), trỏ về `14.225.253.115`:

| Tên | Trỏ về |
|---|---|
| `@` | `14.225.253.115` |
| `www` | `14.225.253.115` |
| `api` | `14.225.253.115` |

Có tuxinh.com thì thêm `@`, `www` của tuxinh.com (Caddy chuyển 301 về tuxinh.vn). Không có thì xem lưu ý ở mục 2.

Kiểm tra: `nslookup api.tuxinh.vn` ra `14.225.253.115` rồi mới sang bước 4.

## 2. Server

```bash
# Tạo thư mục + cron backup 03:00 (chạy bằng root, 1 lần)
ssh root@14.225.253.115 'install -d -o deploy -g deploy /opt/tuxinh-prod /opt/tuxinh-proxy /opt/tuxinh-proxy/sites \
  && install -d -o deploy -g deploy -m 700 /var/backups/tuxinh-prod \
  && echo "0 3 * * * deploy APP_DIR=/opt/tuxinh-prod BACKUP_DIR=/var/backups/tuxinh-prod bash /opt/tuxinh-prod/backup-db.sh >> /var/backups/tuxinh-prod/backup.log 2>&1" >> /etc/cron.d/tuxinh-backup'

# Chép file mẫu .env lên
scp deploy/proxy/.env.example deploy@14.225.253.115:/opt/tuxinh-proxy/
scp deploy/production/.env.example deploy@14.225.253.115:/opt/tuxinh-prod/
ssh deploy@14.225.253.115
```

Trên server:

```bash
# Caddy chung
cd /opt/tuxinh-proxy && mv .env.example .env && chmod 600 .env && nano .env
#   STAGING_DOMAIN=tuxinh.vn, PROD_DOMAIN=tuxinh.vn
#   PROD_ALT_DOMAIN=tuxinh.com — chưa có tuxinh.com thì vẫn để, Caddy chỉ báo lỗi xin chứng chỉ cho tên đó, trang chính không ảnh hưởng

# Production
cd /opt/tuxinh-prod && mv .env.example .env && chmod 600 .env
openssl rand -base64 32   # → POSTGRES_PASSWORD
openssl rand -base64 48   # → JWT_SIGNING_KEY
openssl rand -base64 32   # → BACKUP_PASSPHRASE (lưu thêm 1 bản vào trình quản lý mật khẩu)
grep -E '^(R2_|SMTP_|ADMIN_EMAIL|TURNSTILE|BACKUP_R2_)' /opt/tuxinh/.env   # giá trị của staging để chép sang
nano .env
```

Trong `/opt/tuxinh-prod/.env`:

- `POSTGRES_PASSWORD`, `JWT_SIGNING_KEY`, `BACKUP_PASSPHRASE`: giá trị **mới** vừa tạo, không dùng lại của staging.
- `R2_ENDPOINT`, `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY`: chép từ staging. `R2_BUCKET=tuxinh-images`, `IMAGE_BASE_URL=https://img.tuxinh.vn`.
- `SMTP_*`, `ADMIN_EMAIL`, `TURNSTILE_SECRET_KEY`: chép từ staging (Turnstile: thêm `tuxinh.vn` vào widget trên Cloudflare).
- `BACKUP_R2_*`: chép từ staging nếu có, giữ `BACKUP_R2_PREFIX=production`.

Kiểm tra RAM: `free -h` (2 bộ web + api + db; nên ≥ 4 GB kể cả swap).

## 3. GitHub (repo toanvodang/tuxinh)

**Settings → Environments → New environment** `production` (nên bật *Required reviewers* = chính bạn).

**Settings → Secrets and variables → Actions**:

| Loại | Tên | Giá trị |
|---|---|---|
| Variable | `PROD_DOMAIN` | `tuxinh.vn` |
| Variable | `PROD_HOST` | `14.225.253.115` |
| Variable | `PROD_IMAGE_URL` | `https://img.tuxinh.vn` |
| Variable | `PROD_TURNSTILE_SITE_KEY` | giống `STAGING_TURNSTILE_SITE_KEY` (nếu có) |
| Secret | `PROD_SSH_KEY` | giống `STAGING_SSH_KEY` (nội dung file `tuxinh_deploy`) |
| Secret | `PROD_SSH_KNOWN_HOSTS` | giống `STAGING_SSH_KNOWN_HOSTS` |

GitHub không cho xem lại secret: lấy lại từ file `tuxinh_deploy` trên máy cá nhân, còn known_hosts thì chạy `ssh-keyscan -t ed25519 14.225.253.115`.

## 4. Deploy

**Actions → Deploy production → Run workflow**, ô `ref` để `main`. Mất khoảng 10 phút. Staging mất kết nối vài giây (chuyển sang Caddy chung).

Workflow xanh = `https://tuxinh.vn` lên, nhưng database còn trống.

## 5. Chép database staging sang production

```bash
ssh deploy@14.225.253.115
cd /opt/tuxinh && docker compose exec -T db pg_dump -U tuxinh -d tuxinh -Fc > /tmp/stg.dump
ls -lh /tmp/stg.dump        # phải > 0 byte

cd /opt/tuxinh-prod
docker compose stop api web
docker compose exec -T db pg_restore -U tuxinh -d tuxinh --clean --if-exists --no-owner < /tmp/stg.dump
docker compose start api web
rm /tmp/stg.dump
docker compose logs --tail=100 api   # xem API khởi động không lỗi
```

`pg_restore` có thể báo vài lỗi về extension PostGIS / `spatial_ref_sys`: bỏ qua được. Lỗi khác thì dừng lại xem.

Đi kèm database: tài khoản quản trị, cấu hình Zalo/SĐT shop, 6 người bán mẫu `@example.com` (đã khoá).

## 6. Kiểm tra

- `https://tuxinh.vn`: trang chủ có tin, ảnh hiện; mở vài trang chi tiết; nút Zalo/Gọi đúng số shop.
- `https://www.tuxinh.vn` chuyển về `https://tuxinh.vn`.
- Đăng nhập tài khoản quản trị, thử đăng 1 tin có ảnh rồi xoá.
- Quên mật khẩu → có nhận email (SMTP chạy).
- Ngày hôm sau: `ls /var/backups/tuxinh-prod` có bản backup 03:00.

Lỗi thì xem `cd /opt/tuxinh-prod && docker compose logs api web` và `cd /opt/tuxinh-proxy && docker compose logs caddy`.

## Sau khi chạy ổn

- **Từ giờ đăng hàng trên tuxinh.vn**, không đăng trên staging nữa (tin đăng staging sau thời điểm chép không tự sang).
- Staging và trang thật **dùng chung bucket ảnh**: đừng xoá tin trên staging (có thể xoá mất ảnh của trang thật). Muốn tách hẳn: tạo bucket mới cho staging (vd `tuxinh-images-staging` + `img-staging.tuxinh.vn`), sửa `/opt/tuxinh/.env` và biến `STAGING_IMAGE_URL`.
- Đăng nhập Facebook/Zalo (nếu bật): khai báo callback `https://api.tuxinh.vn/api/v1/auth/external/<facebook|zalo>/callback`.
- Google Search Console / Analytics: điền `PROD_GSC_VERIFICATION`, `PROD_GA_ID` rồi deploy production lại.

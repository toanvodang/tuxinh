# Deploy (staging + production)

Staging và trang thật (production) chạy **chung một VPS**, tách riêng thư mục, database, khoá và bucket ảnh.
Một Caddy dùng chung (`deploy/proxy`) giữ cổng 80/443, lo HTTPS cho cả hai:

| Thư mục trên server | Nội dung | Trong repo |
|---|---|---|
| `/opt/tuxinh-proxy` | Caddy chung | `deploy/proxy` |
| `/opt/tuxinh` | staging: `staging.<domain>`, `api-staging.<domain>` | `deploy/staging` |
| `/opt/tuxinh-prod` | trang thật: `<domain>`, `api.<domain>` (+ `www.`, tên miền phụ chuyển hướng 301) | `deploy/production` |

- **Staging**: mỗi lần push lên `main`, CI chạy → nếu xanh, workflow **Deploy staging** build image, đẩy lên GitHub Container Registry (private) rồi khởi động bản mới.
- **Production**: KHÔNG tự chạy. Thử ổn trên staging rồi vào tab **Actions → Deploy production → Run workflow**. Xem mục [Production](#production).

## Cài lần đầu (khoảng 30 phút)

### 1. Thuê VPS

Ubuntu 24.04 LTS, KVM, ≥ 2 vCPU / 4 GB RAM / SSD. Khi tạo máy, thêm **SSH key** của bạn (không dùng mật khẩu).

Tạo SSH key trên máy bạn (nếu chưa có):

```bash
ssh-keygen -t ed25519 -C "tuxinh"      # tạo ~/.ssh/id_ed25519 (bí mật) và id_ed25519.pub (dán lên nhà cung cấp)
```

### 2. Trỏ tên miền

Tạo 2 bản ghi A trỏ về IP server: `staging.<domain>` và `api-staging.<domain>` (trang thật: xem mục Production).
Nếu dùng Cloudflare: lúc đầu để **DNS only** (đám mây xám) để Caddy xin được chứng chỉ HTTPS.

### 3. Cài server

```bash
scp deploy/server-setup.sh deploy/backup-db.sh root@<IP>:/root/
ssh root@<IP> 'bash /root/server-setup.sh'
```

### 4. Cấu hình ứng dụng trên server

```bash
scp deploy/staging/.env.example deploy@<IP>:/opt/tuxinh/
scp deploy/proxy/.env.example deploy@<IP>:/opt/tuxinh-proxy/
ssh deploy@<IP>
cd /opt/tuxinh && mv .env.example .env && chmod 600 .env && nano .env   # điền DOMAIN, POSTGRES_PASSWORD, JWT_SIGNING_KEY, R2_*, SMTP_*, ADMIN_EMAIL
cd /opt/tuxinh-proxy && mv .env.example .env && chmod 600 .env && nano .env   # STAGING_DOMAIN, PROD_DOMAIN, PROD_ALT_DOMAIN
```

`docker-compose.yml`, Caddyfile... không cần chép tay: GitHub Actions chép mỗi lần deploy.

Bắt buộc để chạy được đủ chức năng: `JWT_SIGNING_KEY` (đăng nhập), `R2_*` + `IMAGE_BASE_URL` (đăng tin có ảnh), `SMTP_*` (xác thực email — chưa xác thực thì không đăng tin được và không thành quản trị viên).
Tài khoản quản trị mẫu (`quan-tri@example.com`...) **không** có trên staging: đăng ký bằng `ADMIN_EMAIL`, xác thực email, rồi `docker compose restart api`.

### 5. Key riêng cho GitHub Actions deploy

Không dùng key cá nhân của bạn cho GitHub. Tạo key riêng, chỉ dùng để deploy:

```bash
ssh-keygen -t ed25519 -f tuxinh_deploy -N "" -C "github-actions-deploy"
ssh-copy-id -i tuxinh_deploy.pub deploy@<IP>
ssh-keyscan -t ed25519 <IP>        # in vân tay server → dùng cho STAGING_SSH_KNOWN_HOSTS
```

### 6. Khai báo trên GitHub

Repo → **Settings → Secrets and variables → Actions**:

| Loại | Tên | Giá trị |
|---|---|---|
| Variable | `STAGING_DOMAIN` | tên miền gốc, vd `tuxinh.vn` |
| Variable | `STAGING_HOST` | IP server |
| Variable | `STAGING_IMAGE_URL` | tên miền công khai của bucket R2 (giống `IMAGE_BASE_URL` trong `.env`) |
| Variable | `STAGING_TURNSTILE_SITE_KEY` | (tuỳ chọn) site key Cloudflare Turnstile |
| Secret | `STAGING_SSH_KEY` | nội dung file `tuxinh_deploy` (khoá bí mật) |
| Secret | `STAGING_SSH_KNOWN_HOSTS` | dòng in ra từ `ssh-keyscan` ở bước 5 |

Xong thì push lên `main` hoặc vào tab **Actions → Deploy staging → Run workflow**.

## Production

> Lần lên tuxinh.vn đầu tiên (20/12/2026, giữ sản phẩm đã đăng trên staging): làm theo [CHUYEN-TUXINH-VN.md](CHUYEN-TUXINH-VN.md). Production dùng chung bucket ảnh `tuxinh-images` với staging.

### Cài lần đầu (server staging đã chạy sẵn)

**1. Kiểm tra RAM.** Hai môi trường = 2 database + 2 API + 2 web. `free -h` trên server: nên có ≥ 4 GB RAM (cộng swap 2 GB do `server-setup.sh` tạo).

**2. Tạo thư mục** (1 lần, bằng root — user `deploy` không có quyền tạo thư mục trong `/opt`):

```bash
ssh root@<IP> 'install -d -o deploy -g deploy /opt/tuxinh-prod /opt/tuxinh-proxy /opt/tuxinh-proxy/sites \
  && install -d -o deploy -g deploy -m 700 /var/backups/tuxinh-prod \
  && echo "0 3 * * * deploy APP_DIR=/opt/tuxinh-prod BACKUP_DIR=/var/backups/tuxinh-prod bash /opt/tuxinh-prod/backup-db.sh >> /var/backups/tuxinh-prod/backup.log 2>&1" >> /etc/cron.d/tuxinh-backup'
```

**3. Tạo file `.env`**:

```bash
scp deploy/proxy/.env.example deploy@<IP>:/opt/tuxinh-proxy/
scp deploy/production/.env.example deploy@<IP>:/opt/tuxinh-prod/
ssh deploy@<IP>
cd /opt/tuxinh-proxy && mv .env.example .env && chmod 600 .env && nano .env   # STAGING_DOMAIN, PROD_DOMAIN, PROD_ALT_DOMAIN
cd /opt/tuxinh-prod && mv .env.example .env && chmod 600 .env && nano .env     # mật khẩu/khoá MỚI, khác staging
openssl rand -base64 32   # → POSTGRES_PASSWORD, BACKUP_PASSPHRASE (lưu thêm 1 bản ngoài server)
openssl rand -base64 48   # → JWT_SIGNING_KEY
```

**4. Cloudflare**

- DNS (tên miền chính, vd `tuxinh.vn`): bản ghi A `@`, `www`, `api` → IP server, **DNS only** (đám mây xám) để Caddy tự xin chứng chỉ HTTPS.
- DNS (tên miền phụ, vd `tuxinh.com`): bản ghi A `@`, `www` → IP server, DNS only. Caddy chuyển hướng 301 về tên miền chính.
- R2: tạo bucket `tuxinh-images-prod`, gắn tên miền `img.<domain>` (Settings → Custom Domains), tạo token R2 *Object Read & Write* riêng cho bucket này → điền `R2_*`, `IMAGE_BASE_URL`.
- Turnstile (nếu dùng): thêm tên miền chính vào widget.

**5. GitHub** → Settings → Environments → tạo `production` (nên bật *Required reviewers* = chính bạn). Rồi Settings → Secrets and variables → Actions:

| Loại | Tên | Giá trị |
|---|---|---|
| Variable | `PROD_DOMAIN` | `tuxinh.vn` |
| Variable | `PROD_HOST` | IP server (giống `STAGING_HOST`) |
| Variable | `PROD_IMAGE_URL` | `https://img.tuxinh.vn` (giống `IMAGE_BASE_URL`) |
| Variable | `PROD_TURNSTILE_SITE_KEY` | (tuỳ chọn) |
| Variable | `PROD_GA_ID` | (tuỳ chọn) `G-...` của Google Analytics 4 |
| Variable | `PROD_GSC_VERIFICATION` | (tuỳ chọn) mã meta Google Search Console |
| Secret | `PROD_SSH_KEY` | giống `STAGING_SSH_KEY` (cùng server) |
| Secret | `PROD_SSH_KNOWN_HOSTS` | giống `STAGING_SSH_KNOWN_HOSTS` |

**6. Deploy**: tab **Actions → Deploy production → Run workflow** (ô `ref` để `main`, hoặc mã commit đã thử trên staging).
Lần đầu cả staging lẫn production cùng chuyển sang Caddy chung: staging mất kết nối vài giây.

**7. Quản trị viên**: đăng ký trên `https://<domain>` bằng `ADMIN_EMAIL`, xác thực email, rồi
`ssh deploy@<IP> 'cd /opt/tuxinh-prod && docker compose restart api'`. Vào **Quản trị → Cấu hình** điền Zalo/SĐT shop.

### Sau này muốn bật đám mây cam (proxy Cloudflare)

Caddy đã đọc IP thật qua `CF-Connecting-IP` (chỉ tin từ dải IP Cloudflare). Trước khi bật: Cloudflare → SSL/TLS → chế độ **Full (strict)**,
và tắt *Always Use HTTPS* (để Caddy gia hạn được chứng chỉ qua HTTP). Staging vẫn để xám.

## Thường dùng

Thay `/opt/tuxinh` bằng `/opt/tuxinh-prod` để làm với trang thật (bản cũ có tag `prod-<mã-commit>`).

```bash
ssh deploy@<IP>
cd /opt/tuxinh
docker compose ps                    # trạng thái
docker compose logs -f --tail=200 api   # log API
IMAGE_TAG=<mã-commit-cũ> docker compose up -d   # quay về bản trước (image cũ vẫn còn trên registry)
bash /opt/tuxinh/backup-db.sh       # backup tay (cron tự chạy 02:30 mỗi ngày; log: /var/backups/tuxinh/backup.log)
APP_DIR=/opt/tuxinh-prod BACKUP_DIR=/var/backups/tuxinh-prod bash /opt/tuxinh-prod/backup-db.sh   # backup tay trang thật (cron 03:00)
cd /opt/tuxinh-proxy && docker compose logs -f --tail=100 caddy   # log Caddy (HTTPS, chứng chỉ)
```

## Backup database lên R2

`deploy/backup-db.sh` dump database ra `/var/backups/tuxinh` (giữ 7 ngày). Khi `.env` có `BACKUP_R2_*`, mỗi bản còn được mã hoá
(gpg AES256 bằng `BACKUP_PASSPHRASE`) và đẩy lên bucket R2 riêng, thư mục `BACKUP_R2_PREFIX` (staging mặc định `db/`, production `production/`). Mỗi lần deploy, GitHub Actions chép bản script
mới nhất vào `/opt/tuxinh/backup-db.sh`.

Cài một lần trên Cloudflare: tạo bucket `tuxinh-backups` (KHÔNG bật Public URL), thêm **Object lifecycle rule** xoá object sau 30 ngày,
tạo token R2 riêng *Object Read & Write* chỉ cho bucket này. `BACKUP_PASSPHRASE` phải lưu thêm một bản ngoài server — mất là không
giải mã được backup.

Khôi phục từ R2 (trên server, thay `<file>` bằng tên bản cần lấy, xem danh sách trong bucket trên Cloudflare):

```bash
cd /opt/tuxinh
# 1. Tải bản mã hoá về (tải tay trên trang bucket Cloudflare rồi scp lên server cũng được)
docker run --rm -v "$PWD:/out" -e AWS_ACCESS_KEY_ID=<key> -e AWS_SECRET_ACCESS_KEY=<secret> -e AWS_DEFAULT_REGION=auto \
  amazon/aws-cli s3 cp s3://tuxinh-backups/db/<file>.dump.gpg   # trang thật: production/<file> /out/ --endpoint-url <R2_ENDPOINT>
# 2. Giải mã (hỏi BACKUP_PASSPHRASE) rồi nạp lại
gpg -d <file>.dump.gpg > restore.dump
docker compose exec -T db pg_restore -U tuxinh -d tuxinh --clean --if-exists < restore.dump
rm restore.dump <file>.dump.gpg
```

## Bảo mật đã có

- Chỉ mở cổng 22, 80, 443; database không mở ra ngoài; SSH chỉ đăng nhập bằng key; fail2ban chặn dò mật khẩu.
- Web staging mở công khai (đã bỏ mật khẩu 09/12/2026; muốn khoá lại thì bỏ comment `basic_auth` trong `deploy/proxy/sites/staging.caddy`); mọi phản hồi có `X-Robots-Tag: noindex` để Google không index.
- Image private trên GitHub; token kéo image chỉ sống trong lúc deploy.
- Bí mật chỉ nằm trong `/opt/tuxinh/.env` (chmod 600) và GitHub Secrets.

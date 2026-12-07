# Deploy staging

Mỗi lần push lên `main`: CI chạy → nếu xanh, workflow **Deploy staging** build image, đẩy lên GitHub Container Registry (private) rồi khởi động bản mới trên server. Web: `https://staging.<domain>` (có mật khẩu), API: `https://api-staging.<domain>`.

## Cài lần đầu (khoảng 30 phút)

### 1. Thuê VPS

Ubuntu 24.04 LTS, KVM, ≥ 2 vCPU / 4 GB RAM / SSD. Khi tạo máy, thêm **SSH key** của bạn (không dùng mật khẩu).

Tạo SSH key trên máy bạn (nếu chưa có):

```bash
ssh-keygen -t ed25519 -C "tuxinh"      # tạo ~/.ssh/id_ed25519 (bí mật) và id_ed25519.pub (dán lên nhà cung cấp)
```

### 2. Trỏ tên miền

Tạo 2 bản ghi A trỏ về IP server: `staging.<domain>` và `api-staging.<domain>`.
Nếu dùng Cloudflare: lúc đầu để **DNS only** (đám mây xám) để Caddy xin được chứng chỉ HTTPS.

### 3. Cài server

```bash
scp deploy/server-setup.sh deploy/backup-db.sh root@<IP>:/root/
ssh root@<IP> 'bash /root/server-setup.sh'
```

### 4. Cấu hình ứng dụng trên server

```bash
scp deploy/staging/docker-compose.yml deploy/staging/Caddyfile deploy/staging/.env.example deploy@<IP>:/opt/tuxinh/
ssh deploy@<IP>
cd /opt/tuxinh && mv .env.example .env && chmod 600 .env && nano .env   # điền DOMAIN, POSTGRES_PASSWORD, BASIC_AUTH_*, JWT_SIGNING_KEY, R2_*, SMTP_*, ADMIN_EMAIL
```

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

## Thường dùng

```bash
ssh deploy@<IP>
cd /opt/tuxinh
docker compose ps                    # trạng thái
docker compose logs -f --tail=200 api   # log API
IMAGE_TAG=<mã-commit-cũ> docker compose up -d   # quay về bản trước (image cũ vẫn còn trên registry)
/usr/local/bin/tuxinh-backup-db      # backup tay
```

## Bảo mật đã có

- Chỉ mở cổng 22, 80, 443; database không mở ra ngoài; SSH chỉ đăng nhập bằng key; fail2ban chặn dò mật khẩu.
- Web staging có mật khẩu; mọi phản hồi có `X-Robots-Tag: noindex` để Google không index.
- Image private trên GitHub; token kéo image chỉ sống trong lúc deploy.
- Bí mật chỉ nằm trong `/opt/tuxinh/.env` (chmod 600) và GitHub Secrets.

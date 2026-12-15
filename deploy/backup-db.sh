#!/usr/bin/env bash
# Backup database PostgreSQL của Tủ Xinh ra file nén (định dạng custom của pg_dump, khôi phục bằng pg_restore).
# Cron chạy hằng ngày lúc 02:30 (xem server-setup.sh). Giữ KEEP_DAYS ngày gần nhất trên server.
#
# Backup nằm trên cùng máy với database thì máy hỏng là mất cả hai, nên khi .env có BACKUP_R2_BUCKET,
# mỗi bản còn được MÃ HOÁ (gpg AES256, mật khẩu BACKUP_PASSPHRASE) rồi đẩy lên bucket R2 riêng (chỉ dùng cho backup,
# không công khai). Bản trên R2 tự xoá theo lifecycle rule của bucket (đặt trên Cloudflare).
#
# Các biến đọc từ /opt/tuxinh/.env:
#   R2_ENDPOINT                 dùng chung với kho ảnh
#   BACKUP_R2_BUCKET            vd tuxinh-backups
#   BACKUP_R2_ACCESS_KEY_ID     token R2 riêng, chỉ có quyền trên bucket backup
#   BACKUP_R2_SECRET_ACCESS_KEY
#   BACKUP_R2_PREFIX            thư mục trong bucket, mặc định "db" (staging); production đặt "production"
#   BACKUP_PASSPHRASE           mật khẩu mã hoá — LƯU THÊM MỘT BẢN NGOÀI SERVER, mất là không giải mã được backup
#
# Production chạy cùng máy: APP_DIR=/opt/tuxinh-prod BACKUP_DIR=/var/backups/tuxinh-prod bash backup-db.sh
#
# Khôi phục (xem thêm deploy/README.md):
#   gpg -d tuxinh-....dump.gpg > file.dump        # chỉ khi lấy bản từ R2
#   docker compose -f /opt/tuxinh/docker-compose.yml exec -T db pg_restore -U tuxinh -d tuxinh --clean --if-exists < file.dump
set -euo pipefail

APP_DIR="${APP_DIR:-/opt/tuxinh}"
BACKUP_DIR="${BACKUP_DIR:-/var/backups/tuxinh}"
KEEP_DAYS="${KEEP_DAYS:-7}"
STAMP="$(date +%Y%m%d-%H%M%S)"
FILE="$BACKUP_DIR/tuxinh-$STAMP.dump"

# Đọc một biến trong .env mà không source cả file (.env có chuỗi chứa $ của Caddy).
envval() { grep -m1 "^$1=" "$APP_DIR/.env" | cut -d= -f2- || true; }

mkdir -p "$BACKUP_DIR"
# docker compose đọc thư mục hiện tại; chạy bằng `sudo -u deploy` từ /root sẽ lỗi "stat .: permission denied".
cd "$APP_DIR"
docker compose -f "$APP_DIR/docker-compose.yml" --env-file "$APP_DIR/.env" exec -T db \
  pg_dump -U tuxinh -d tuxinh --format=custom --compress=6 > "$FILE.tmp"
mv "$FILE.tmp" "$FILE"
chmod 600 "$FILE"

find "$BACKUP_DIR" -name 'tuxinh-*.dump' -mtime +"$KEEP_DAYS" -delete
echo "$(date -Is) backup ok: $FILE ($(du -h "$FILE" | cut -f1))"

BUCKET="$(envval BACKUP_R2_BUCKET)"
if [[ -z "$BUCKET" ]]; then
  echo "$(date -Is) bỏ qua R2: chưa khai báo BACKUP_R2_BUCKET"
  exit 0
fi

PREFIX="$(envval BACKUP_R2_PREFIX)"
PREFIX="${PREFIX:-db}"

PASSPHRASE="$(envval BACKUP_PASSPHRASE)"
if [[ ${#PASSPHRASE} -lt 20 ]]; then
  echo "$(date -Is) LỖI: BACKUP_PASSPHRASE trống hoặc ngắn hơn 20 ký tự — không đẩy bản chưa mã hoá lên R2" >&2
  exit 1
fi

# Mã hoá. Mật khẩu đi qua file descriptor, không hiện trong danh sách tiến trình.
ENC="$FILE.gpg"
trap 'rm -f "$ENC"' EXIT
gpg --batch --yes --quiet --pinentry-mode loopback --passphrase-fd 3 \
  --symmetric --cipher-algo AES256 --compress-algo none -o "$ENC" "$FILE" 3<<<"$PASSPHRASE"
chmod 600 "$ENC"

# Đẩy lên R2 bằng image aws-cli chính thức (server không cài sẵn aws-cli). Key đi qua biến môi trường.
# R2 chưa hỗ trợ đủ checksum mặc định của aws-cli bản mới → chỉ tính khi bắt buộc.
AWS_ACCESS_KEY_ID="$(envval BACKUP_R2_ACCESS_KEY_ID)" \
AWS_SECRET_ACCESS_KEY="$(envval BACKUP_R2_SECRET_ACCESS_KEY)" \
docker run --rm -v "$BACKUP_DIR:/backup:ro" \
  -e AWS_ACCESS_KEY_ID -e AWS_SECRET_ACCESS_KEY -e AWS_DEFAULT_REGION=auto \
  -e AWS_REQUEST_CHECKSUM_CALCULATION=when_required -e AWS_RESPONSE_CHECKSUM_VALIDATION=when_required \
  amazon/aws-cli s3 cp "/backup/$(basename "$ENC")" "s3://$BUCKET/$PREFIX/$(basename "$ENC")" \
  --endpoint-url "$(envval R2_ENDPOINT)" --only-show-errors

echo "$(date -Is) R2 ok: s3://$BUCKET/$PREFIX/$(basename "$ENC") ($(du -h "$ENC" | cut -f1))"

#!/usr/bin/env bash
# Backup database PostgreSQL của Tủ Xinh ra file nén (định dạng custom của pg_dump, khôi phục bằng pg_restore).
# Cron chạy hằng ngày (xem server-setup.sh). Giữ KEEP_DAYS ngày gần nhất.
#
# QUAN TRỌNG cho production: backup nằm trên cùng máy với database thì máy hỏng là mất cả hai.
# Khi lên production, đẩy thêm bản backup sang Cloudflare R2 (aws s3 cp ... --endpoint-url <R2>).
#
# Khôi phục:
#   docker compose -f /opt/tuxinh/docker-compose.yml exec -T db pg_restore -U tuxinh -d tuxinh --clean --if-exists < file.dump
set -euo pipefail

APP_DIR="${APP_DIR:-/opt/tuxinh}"
BACKUP_DIR="${BACKUP_DIR:-/var/backups/tuxinh}"
KEEP_DAYS="${KEEP_DAYS:-7}"
STAMP="$(date +%Y%m%d-%H%M%S)"
FILE="$BACKUP_DIR/tuxinh-$STAMP.dump"

mkdir -p "$BACKUP_DIR"
docker compose -f "$APP_DIR/docker-compose.yml" --env-file "$APP_DIR/.env" exec -T db \
  pg_dump -U tuxinh -d tuxinh --format=custom --compress=6 > "$FILE.tmp"
mv "$FILE.tmp" "$FILE"
chmod 600 "$FILE"

find "$BACKUP_DIR" -name 'tuxinh-*.dump' -mtime +"$KEEP_DAYS" -delete
echo "$(date -Is) backup ok: $FILE ($(du -h "$FILE" | cut -f1))"

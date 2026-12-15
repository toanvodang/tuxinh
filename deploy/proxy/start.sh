#!/usr/bin/env bash
# Khởi động hoặc nạp lại Caddy chung (/opt/tuxinh-proxy). GitHub Actions gọi sau mỗi lần deploy.
#   bash start.sh check   chỉ kiểm tra .env, không đụng gì (chạy TRƯỚC khi khởi động lại web/api)
#   bash start.sh         kiểm tra + khởi động/nạp lại Caddy
set -euo pipefail

DIR="$(cd "$(dirname "$0")" && pwd)"
cd "$DIR"

for name in STAGING_DOMAIN PROD_DOMAIN PROD_ALT_DOMAIN; do
  if ! grep -q "^$name=." .env 2>/dev/null; then
    echo "Thiếu $name trong $DIR/.env (xem deploy/README.md, mục Production → Cài lần đầu)." >&2
    exit 1
  fi
done
[[ "${1:-}" == "check" ]] && exit 0

docker network inspect tuxinh-edge >/dev/null 2>&1 || docker network create tuxinh-edge >/dev/null

# Chuyển đổi 1 lần (12/2026): trước đây Caddy nằm trong project staging và giữ cổng 80/443.
docker rm -f tuxinh-staging-caddy-1 >/dev/null 2>&1 || true

docker compose up -d
# Caddyfile/sites được chép đè nhưng container không đổi cấu hình nên không tự khởi động lại: nạp lại tay.
docker compose exec -T caddy caddy reload --config /etc/caddy/Caddyfile

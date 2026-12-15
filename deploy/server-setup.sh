#!/usr/bin/env bash
# Cài server Ubuntu 24.04 lần đầu cho Tủ Xinh (staging hoặc production).
# Chạy 1 lần bằng root, SAU KHI đã đăng nhập được bằng SSH key:
#   scp deploy/server-setup.sh root@<IP>:/root/ && ssh root@<IP> 'bash /root/server-setup.sh'
#
# Làm gì:
#   - Cập nhật hệ thống, tự cài bản vá bảo mật (unattended-upgrades)
#   - Tạo swap 2GB nếu máy chưa có
#   - Cài Docker Engine + Compose từ kho chính thức của Docker
#   - Tạo user "deploy" (GitHub Actions dùng user này), chép SSH key của root sang
#   - Firewall: chỉ mở 22 (SSH), 80, 443. Database KHÔNG mở ra ngoài.
#   - Tắt đăng nhập SSH bằng mật khẩu, chặn dò mật khẩu (fail2ban)
#   - Tạo /opt/tuxinh và lịch backup database hằng ngày
set -euo pipefail

if [[ $EUID -ne 0 ]]; then
  echo "Hãy chạy bằng root." >&2
  exit 1
fi

if [[ ! -s /root/.ssh/authorized_keys ]]; then
  echo "Chưa có SSH key trong /root/.ssh/authorized_keys. Thêm key trước, nếu không sẽ tự khoá mình ngoài server." >&2
  exit 1
fi

export DEBIAN_FRONTEND=noninteractive

echo "==> Cập nhật hệ thống"
apt-get update -y
apt-get upgrade -y
apt-get install -y ca-certificates curl gnupg ufw fail2ban unattended-upgrades
dpkg-reconfigure -f noninteractive unattended-upgrades

echo "==> Swap 2GB (VPS thường không có sẵn; thiếu RAM thì kernel giết container thay vì chậm lại)"
if ! swapon --show | grep -q .; then
  fallocate -l 2G /swapfile
  chmod 600 /swapfile
  mkswap /swapfile
  swapon /swapfile
  grep -q '^/swapfile ' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi
echo 'vm.swappiness=10' > /etc/sysctl.d/99-tuxinh-swap.conf
sysctl -p /etc/sysctl.d/99-tuxinh-swap.conf

echo "==> Cài Docker"
install -m 0755 -d /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
chmod a+r /etc/apt/keyrings/docker.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
  > /etc/apt/sources.list.d/docker.list
apt-get update -y
apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
systemctl enable --now docker

# Giới hạn log container để không đầy ổ đĩa.
cat > /etc/docker/daemon.json <<'JSON'
{
  "log-driver": "json-file",
  "log-opts": { "max-size": "20m", "max-file": "5" }
}
JSON
systemctl restart docker

echo "==> Tạo user deploy"
if ! id deploy >/dev/null 2>&1; then
  adduser --disabled-password --gecos "" deploy
fi
usermod -aG docker deploy
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
cp /root/.ssh/authorized_keys /home/deploy/.ssh/authorized_keys
chown deploy:deploy /home/deploy/.ssh/authorized_keys
chmod 600 /home/deploy/.ssh/authorized_keys

echo "==> Firewall"
ufw default deny incoming
ufw default allow outgoing
ufw allow OpenSSH
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp   # HTTP/3
ufw --force enable
# Lưu ý: Docker tự mở cổng của container bỏ qua ufw. Vì vậy docker-compose chỉ publish 80/443 (Caddy),
# database và API chỉ nằm trong mạng nội bộ Docker.

echo "==> Siết SSH"
cat > /etc/ssh/sshd_config.d/99-tuxinh.conf <<'CONF'
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin prohibit-password
CONF
systemctl reload ssh || systemctl reload sshd
systemctl enable --now fail2ban

echo "==> Thư mục ứng dụng + backup"
# /opt/tuxinh = staging, /opt/tuxinh-prod = trang thật, /opt/tuxinh-proxy = Caddy dùng chung (deploy/proxy).
install -d -o deploy -g deploy /opt/tuxinh /opt/tuxinh-prod /opt/tuxinh-proxy /opt/tuxinh-proxy/sites
install -d -o deploy -g deploy -m 700 /var/backups/tuxinh /var/backups/tuxinh-prod
if [[ -f /root/backup-db.sh ]]; then
  install -o deploy -g deploy -m 644 /root/backup-db.sh /opt/tuxinh/backup-db.sh
  install -o deploy -g deploy -m 644 /root/backup-db.sh /opt/tuxinh-prod/backup-db.sh
fi
# Script nằm trong thư mục ứng dụng: mỗi lần deploy, GitHub Actions chép bản mới nhất đè lên.
cat > /etc/cron.d/tuxinh-backup <<'CRON'
# Backup database Tủ Xinh mỗi ngày (giờ server): staging 02:30, trang thật 03:00.
30 2 * * * deploy bash /opt/tuxinh/backup-db.sh >> /var/backups/tuxinh/backup.log 2>&1
0 3 * * * deploy APP_DIR=/opt/tuxinh-prod BACKUP_DIR=/var/backups/tuxinh-prod bash /opt/tuxinh-prod/backup-db.sh >> /var/backups/tuxinh-prod/backup.log 2>&1
CRON

echo
echo "Xong. Bước tiếp theo: xem deploy/README.md"
echo "  1. Tạo .env cho /opt/tuxinh-proxy, /opt/tuxinh (staging), /opt/tuxinh-prod (trang thật)"
echo "  2. Khai báo secrets/variables trên GitHub rồi push lên main / chạy Deploy production"

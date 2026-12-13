#!/usr/bin/env bash
# One-time hardening + setup for a fresh Ubuntu 24.04 LTS VPS (2 vCPU / 2-4 GB is enough).
# Run as root from the provider console or your first SSH session:
#
#   ADMIN_USER=jason ADMIN_SSH_KEY="ssh-ed25519 AAAA... you@laptop" bash bootstrap.sh
#
# What it does:
#   * creates an admin user (sudo, SSH key only) and a 'deploy' user that can only run the deploy script
#   * SSH: no root login, no passwords, modern ciphers only
#   * firewall: only 22, 80, 443 open; fail2ban for SSH
#   * automatic security updates (with reboot at 03:30 if a kernel update needs it)
#   * 2 GB swap so a memory spike doesn't kill PostgreSQL
#   * Docker Engine from Docker's own repository, with log rotation and no-new-privileges by default
#   * /opt/nexus layout with root-only secrets
set -euo pipefail

: "${ADMIN_USER:?set ADMIN_USER}"
: "${ADMIN_SSH_KEY:?set ADMIN_SSH_KEY (your public key)}"

[[ $EUID -eq 0 ]] || { echo "run as root"; exit 1; }
export DEBIAN_FRONTEND=noninteractive

echo "==> packages"
apt-get update -y
apt-get upgrade -y
apt-get install -y ca-certificates curl gnupg ufw fail2ban unattended-upgrades apt-listchanges age jq

echo "==> admin user"
id "$ADMIN_USER" &>/dev/null || adduser --disabled-password --gecos "" "$ADMIN_USER"
usermod -aG sudo "$ADMIN_USER"
install -d -m 700 -o "$ADMIN_USER" -g "$ADMIN_USER" "/home/$ADMIN_USER/.ssh"
echo "$ADMIN_SSH_KEY" > "/home/$ADMIN_USER/.ssh/authorized_keys"
chown "$ADMIN_USER:$ADMIN_USER" "/home/$ADMIN_USER/.ssh/authorized_keys"
chmod 600 "/home/$ADMIN_USER/.ssh/authorized_keys"
# sudo with the account password (set one now): key-only SSH + password sudo = two factors for root.
echo "Set a sudo password for $ADMIN_USER:"; passwd "$ADMIN_USER"

echo "==> deploy user (CI): may only run /opt/nexus/bin/deploy.sh via an SSH forced command"
id deploy &>/dev/null || adduser --disabled-password --gecos "" deploy
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
touch /home/deploy/.ssh/authorized_keys
chown deploy:deploy /home/deploy/.ssh/authorized_keys && chmod 600 /home/deploy/.ssh/authorized_keys
cat > /etc/sudoers.d/deploy <<'EOF'
deploy ALL=(root) NOPASSWD: /opt/nexus/bin/deploy.sh
EOF
chmod 440 /etc/sudoers.d/deploy

echo "==> SSH hardening"
cat > /etc/ssh/sshd_config.d/10-hardening.conf <<EOF
PermitRootLogin no
PasswordAuthentication no
KbdInteractiveAuthentication no
PubkeyAuthentication yes
AuthenticationMethods publickey
PermitEmptyPasswords no
X11Forwarding no
AllowAgentForwarding no
AllowTcpForwarding no
MaxAuthTries 3
LoginGraceTime 20
ClientAliveInterval 300
ClientAliveCountMax 2
AllowUsers $ADMIN_USER deploy
KexAlgorithms sntrup761x25519-sha512@openssh.com,curve25519-sha256,curve25519-sha256@libssh.org
Ciphers chacha20-poly1305@openssh.com,aes256-gcm@openssh.com,aes128-gcm@openssh.com
MACs hmac-sha2-512-etm@openssh.com,hmac-sha2-256-etm@openssh.com
EOF
sshd -t && systemctl reload ssh

echo "==> firewall"
ufw default deny incoming
ufw default allow outgoing
ufw limit 22/tcp
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp   # HTTP/3
ufw --force enable

cat > /etc/fail2ban/jail.d/sshd.local <<'EOF'
[sshd]
enabled = true
backend = systemd
maxretry = 5
findtime = 10m
bantime = 1h
EOF
systemctl enable --now fail2ban

echo "==> automatic security updates"
cat > /etc/apt/apt.conf.d/52nexus-unattended <<'EOF'
Unattended-Upgrade::Automatic-Reboot "true";
Unattended-Upgrade::Automatic-Reboot-Time "03:30";
Unattended-Upgrade::Remove-Unused-Dependencies "true";
EOF
dpkg-reconfigure -f noninteractive unattended-upgrades

echo "==> kernel / network hardening"
cat > /etc/sysctl.d/90-nexus.conf <<'EOF'
net.ipv4.conf.all.rp_filter = 1
net.ipv4.conf.default.rp_filter = 1
net.ipv4.conf.all.accept_redirects = 0
net.ipv6.conf.all.accept_redirects = 0
net.ipv4.conf.all.send_redirects = 0
net.ipv4.tcp_syncookies = 1
kernel.kptr_restrict = 2
kernel.dmesg_restrict = 1
vm.swappiness = 10
EOF
sysctl --system >/dev/null

echo "==> swap"
if ! swapon --show | grep -q /swapfile; then
  fallocate -l 2G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

echo "==> Docker Engine (official repository)"
install -m 0755 -d /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
chmod a+r /etc/apt/keyrings/docker.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
  > /etc/apt/sources.list.d/docker.list
apt-get update -y
apt-get install -y docker-ce docker-ce-cli containerd.io docker-compose-plugin
cat > /etc/docker/daemon.json <<'EOF'
{
  "log-driver": "local",
  "log-opts": { "max-size": "10m", "max-file": "3" },
  "no-new-privileges": true,
  "live-restore": true,
  "userland-proxy": false
}
EOF
systemctl restart docker
# Note: the admin user is NOT added to the docker group (that would be root without a password). Use sudo.

echo "==> /opt/nexus layout"
install -d -m 755 /opt/nexus /opt/nexus/bin /opt/nexus/platform /opt/nexus/caddy/sites /opt/nexus/apps
install -d -m 700 /opt/nexus/secrets /opt/nexus/backups

cat <<EOF

Done. Next steps (from your laptop, as $ADMIN_USER):
  1. Open a NEW ssh session as $ADMIN_USER before closing this one, to confirm key login works.
  2. Follow deploy/README.md: copy the platform files, run make-secrets.sh, start the platform, then the apps.
EOF

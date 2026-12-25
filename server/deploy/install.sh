#!/bin/sh
# Installs or updates the UN3 match server on a Linux machine with systemd (Ubuntu, Debian, ...). Run as root: sudo sh install.sh
set -eu
PORT=47733
[ "$(id -u)" = 0 ] || { echo "Please run: sudo sh install.sh"; exit 1; }
cd "$(dirname "$0")"
FILE="un3-server-$(uname -m)"
[ -f "$FILE" ] || { echo "There is no server program for this machine ($(uname -m))."; exit 1; }
install -m 755 "$FILE" /usr/local/bin/un3-server.new
mv /usr/local/bin/un3-server.new /usr/local/bin/un3-server
# DynamicUser: runs as a user of its own that owns nothing and cannot write anywhere
cat > /etc/systemd/system/un3-server.service <<UNIT
[Unit]
Description=Ultimate Ninja 3 match server
After=network-online.target
Wants=network-online.target

[Service]
ExecStart=/usr/local/bin/un3-server $PORT
Restart=always
RestartSec=3
DynamicUser=yes
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
PrivateDevices=yes
CapabilityBoundingSet=
RestrictAddressFamilies=AF_INET
MemoryMax=128M

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable un3-server >/dev/null 2>&1
systemctl restart un3-server
if command -v ufw >/dev/null && ufw status | grep -q "Status: active"; then ufw allow $PORT/udp >/dev/null; echo "Opened UDP port $PORT in the firewall."; fi
sleep 1
if systemctl is-active --quiet un3-server; then
  echo "The match server is running on UDP port $PORT and starts again by itself."
  echo "If your provider has its own firewall page, allow UDP port $PORT there too."
else
  echo "It did not start. The reason:"; journalctl -u un3-server -n 15 --no-pager; exit 1
fi

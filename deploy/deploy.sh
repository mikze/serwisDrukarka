#!/usr/bin/env bash
# Buduje aplikację LOKALNIE i wysyła na serwer tylko gotową publikację.
# Na serwerze nie ma żadnego buildu. Katalog data/ na serwerze nie jest ruszany.
set -euo pipefail

HOST="${HOST:-serwer}"
REMOTE_DIR='$HOME/apps/zdalne-drukowanie'
ROOT="$(cd "$(dirname "$0")/.." && pwd)"

echo "==> Build frontendu (wynik do backend/PrintShare/wwwroot)"
(cd "$ROOT/frontend" && npm install --no-audit --no-fund && npm run build)

echo "==> Publikacja backendu do publish/"
dotnet publish "$ROOT/backend/PrintShare/PrintShare.csproj" -c Release -o "$ROOT/publish"

echo "==> Wysyłka publikacji na $HOST"
ssh "$HOST" "mkdir -p $REMOTE_DIR/publish"
tar -C "$ROOT/publish" -czf - . | ssh "$HOST" "tar -C $REMOTE_DIR/publish -xzf -"

echo "==> Restart aplikacji na serwerze"
ssh "$HOST" bash -s <<EOF
set -euo pipefail
cd $REMOTE_DIR/publish
if [ -f app.pid ] && kill -0 "\$(cat app.pid)" 2>/dev/null; then
  kill "\$(cat app.pid)"
  sleep 2
fi
set -a; . $REMOTE_DIR/secrets.env; set +a
nohup dotnet PrintShare.dll > app.log 2>&1 &
echo \$! > app.pid
sleep 3
curl -s -m 5 http://127.0.0.1:8090/api/health && echo
EOF

echo "Gotowe: http://192.168.100.59:8090 (LAN) lub http://10.8.0.3:8090 (VPN)"

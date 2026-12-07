#!/usr/bin/env bash
# Dev helper: (re)start the local Postgres and the API after a container restart. Dev credentials only.
set -e
export PATH=$PATH:/opt/dotnet DOTNET_ROOT=/opt/dotnet
export PGPASSWORD=${PGPASSWORD:-devpassword}
pg_isready -p 5433 -q || sudo -n pg_ctlcluster 17 main start >/dev/null
for i in $(seq 1 20); do pg_isready -p 5433 -q && break; sleep 1; done
# A fresh sandbox has an empty cluster: pull the newest dump from R2 before the API applies its migrations.
REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export KANYE_R2_ENV="${KANYE_R2_ENV:-$([ -f "$REPO_ROOT/.secrets/r2.env" ] && echo "$REPO_ROOT/.secrets/r2.env" || echo "$HOME/.kanye/r2.env")}"
if [ -f "$KANYE_R2_ENV" ] && ! PGPASSWORD="$PGPASSWORD" psql -h 127.0.0.1 -p 5433 -U postgres -d rbx -tAc 'select 1 from users limit 1' >/dev/null 2>&1; then
  echo "empty database; restoring the newest R2 dump"
  "$(cd "$(dirname "$0")/../tools" && pwd)/db-restore.sh" || echo "restore failed; continuing with an empty database"
fi
export ConnectionStrings__Default="Host=localhost;Port=5433;Database=rbx;Username=postgres;Password=${PGPASSWORD};Maximum Pool Size=30"
# Schema comes from Data/Migrations; the app only applies it when this is on.
export Database__MigrateOnStartup=${DATABASE_MIGRATE_ON_STARTUP:-true}
export Pages__Root="$(cd "$(dirname "$0")/../pages" && pwd)" ASPNETCORE_URLS=${ASPNETCORE_URLS:-http://0.0.0.0:12000}   # must match the tunnel ingress (127.0.0.1:12000) and the forwarded port
# The Safety Toolbox is served on the admin.<domain> host only (admin.kanye.fit through the Cloudflare tunnel).
# Set Admin__AllowAnyHost=true to also serve it at /__admin/ on this host (e.g. when the tunnel is down).
export Admin__AllowAnyHost=${ADMIN_ALLOW_ANY_HOST:-false}
export Uploads__Dir="$(cd "$(dirname "$0")" && pwd)/uploads"   # uploaded group images (git-ignored)
pkill -f 'dotnet run --project src/Rbx[.]Api' || true; pkill -f 'bin/Debug/net8[.]0/Rbx[.]Api' || true
# Rendering service (render/server.js): separate process on 127.0.0.1:5098; uses render/.secrets/alt.cookie only if present.
R="$(cd "$(dirname "$0")/../render" && pwd)"
pkill -f 'node server[.]js' || true; for i in $(seq 1 20); do curl -s -m 1 127.0.0.1:5098/health >/dev/null || break; sleep 0.5; done   # wait for the old service to release its port
( cd "$R" && [ -f .secrets/alt.cookie ] && export RBX_COOKIE_FILE="$R/.secrets/alt.cookie"; setsid nohup node server.js > /tmp/render.log 2>&1 < /dev/null & )
cd "$(dirname "$0")" && setsid nohup dotnet run --project src/Rbx.Api --no-launch-profile > /tmp/api.log 2>&1 < /dev/null &
APIPORT="${ASPNETCORE_URLS##*:}"; for i in $(seq 1 90); do curl -s -m 2 "localhost:${APIPORT}/health" >/dev/null && break; sleep 1; done
curl -s -m 2 "localhost:${APIPORT}/health" >/dev/null || { echo "api did not start; see /tmp/api.log"; exit 1; }
echo "api up on ${APIPORT}"
# Public tunnel (kanye.fit + admin.kanye.fit). Only /workspace survives a sandbox reset, so the token belongs in
# .secrets/tunnel.token inside the repo (git-ignored); ~/.kanye is kept as a fallback and CLOUDFLARE_TUNNEL_TOKEN wins.
REPO="$REPO_ROOT"
TUNNEL_TOKEN="${CLOUDFLARE_TUNNEL_TOKEN:-$(cat "$REPO/.secrets/tunnel.token" 2>/dev/null || cat "$HOME/.kanye/tunnel.token" 2>/dev/null)}"
if [ -n "$TUNNEL_TOKEN" ] && command -v cloudflared >/dev/null && ! pgrep -f 'cloudflared tunnel' >/dev/null; then
  setsid nohup env TUNNEL_TOKEN="$TUNNEL_TOKEN" cloudflared tunnel --no-autoupdate run > /tmp/cloudflared.log 2>&1 < /dev/null &   # env, not --token: argv is world-readable
  echo "tunnel starting (see /tmp/cloudflared.log)"
elif [ -z "$TUNNEL_TOKEN" ]; then
  echo "no tunnel token (set CLOUDFLARE_TUNNEL_TOKEN or .secrets/tunnel.token); kanye.fit will answer 1033"
fi
exit 0

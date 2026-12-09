#!/bin/sh
# SPDX-License-Identifier: AGPL-3.0-only
# Sunucudaki CouchSubs günlüklerini SSH ile izler (Ctrl+C ile çıkılır).
#   ./linux/couchsubs-logs.sh kullanici@sunucu               # uygulama günlüğü (panelin "Günlük"ü ile aynı satırlar)
#   ./linux/couchsubs-logs.sh kullanici@sunucu remoteplay    # PS5/Xbox bağlantısının ayrıntılı günlüğü (remoteplay.log)
#   ./linux/couchsubs-logs.sh kullanici@sunucu status        # konteyner durumu, imajlar, bellek/CPU
set -eu
[ $# -ge 1 ] || { sed -n '3,6p' "$0" | sed 's/^# \{0,1\}//'; exit 2; }
TARGET=$1
WHAT=${2:-app}
DIR=${COUCHSUBS_REMOTE_DIR:-couchsubs}
COMPOSE="docker compose -f '$DIR/linux/compose.yml'"
case "$WHAT" in
  app) ssh -t "$TARGET" "$COMPOSE logs -f --tail=200" ;;
  remoteplay) ssh -t "$TARGET" "$COMPOSE exec couchsubs tail -n 200 -F /data/remoteplay.log" ;;
  status) ssh "$TARGET" "$COMPOSE ps; echo; docker image ls couchsubs-linux; echo; docker stats --no-stream \$($COMPOSE ps -q)" ;;
  *) echo "Bilinmeyen: $WHAT (app, remoteplay, status)" >&2; exit 2 ;;
esac

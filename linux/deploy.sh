#!/bin/sh
# SPDX-License-Identifier: AGPL-3.0-only
# CouchSubs Linux sunucusunu SSH ile ev sunucusuna kurar ya da günceller. İmaj sunucuda derlenir.
#   ./linux/deploy.sh kullanici@sunucu             # eşitle, derle, başlat (yeniden çalıştırmak güvenli: güncelleme)
#   ./linux/deploy.sh kullanici@sunucu --setup     # ilk kez: Docker'ı kur, güvenlik duvarını ayarla (sudo parolası sorar)
#   ./linux/deploy.sh kullanici@sunucu --test      # testleri sunucuda, imajla aynı ortamda çalıştır
#   ./linux/deploy.sh kullanici@sunucu --rollback  # bir önceki imaja dön
#   ./linux/deploy.sh kullanici@sunucu --dry-run   # yalnız neyin gönderileceğini göster
# Ortam: COUCHSUBS_REMOTE_DIR (sunucuda, ev klasörüne göre; varsayılan couchsubs), COUCHSUBS_TV_RELEASE (Android TV APK sürümü).
# Sunucudaki ayarlar (ses kipi, çözünürlük, otomatik başlatma) <uzak klasör>/linux/.env dosyasındadır; eşitleme ona dokunmaz.
set -eu

usage() { sed -n '3,10p' "$0" | sed 's/^# \{0,1\}//'; exit 2; }
[ $# -ge 1 ] || usage
TARGET=$1
shift
MODE=deploy
case "${1:-}" in
  "") ;;
  --setup) MODE=setup ;;
  --test) MODE=test ;;
  --rollback) MODE=rollback ;;
  --dry-run) MODE=dry ;;
  *) usage ;;
esac
REMOTE_DIR=${COUCHSUBS_REMOTE_DIR:-couchsubs}
IMAGE=couchsubs-linux
cd "$(dirname "$0")/.."

remote() { ssh -o ServerAliveInterval=30 "$TARGET" "$@"; }

if [ "$MODE" = setup ]; then
  scp -q linux/server-setup.sh "$TARGET:/tmp/couchsubs-server-setup.sh"
  ssh -t "$TARGET" "sh /tmp/couchsubs-server-setup.sh; rm -f /tmp/couchsubs-server-setup.sh"
  exit 0
fi

if [ "$MODE" = rollback ]; then
  remote "set -e; cd '$REMOTE_DIR'
    docker image inspect $IMAGE:previous >/dev/null 2>&1 || { echo 'Geri dönülecek önceki imaj yok ($IMAGE:previous).'; exit 1; }
    # containerd imaj deposunda etiketi kalkan imaj kimliğiyle etiketlenemez; takas ad üzerinden yapılır.
    docker tag $IMAGE:latest $IMAGE:swap 2>/dev/null || true
    docker tag $IMAGE:previous $IMAGE:latest
    if docker image inspect $IMAGE:swap >/dev/null 2>&1; then docker tag $IMAGE:swap $IMAGE:previous; docker image rm $IMAGE:swap >/dev/null; fi
    docker compose -f linux/compose.yml up -d --no-build
    echo 'Önceki imaja dönüldü (yeniden --rollback ile ileri alınır).'"
  exit 0
fi

# Yalnız imajın derlenmesi için gerekenler gönderilir (linux/Dockerfile'daki COPY satırları); .git ve derleme çıktıları gönderilmez.
PATHS="linux/Dockerfile linux/compose.yml linux/build.sh linux/fetch-androidtv-apk.py linux/xbox-bench.cjs
  linux/CouchSubs.Linux linux/CouchSubs.Linux.Tests .dockerignore
  design core/Sources/CouchSubsCore/Resources mac/CouchSubs/Resources/Localizable.xcstrings
  remoteplay/Tests/RemotePlayTests/Fixtures/sample-1080p.h264
  linux/ct2 windows/ct2
  windows/Directory.Build.props windows/src windows/native windows/xbox-bridge tv-webos third-party"

# chiaki-ng alt modülleri ve yamaları yerelde hazırlanır (linux/build.sh ile aynı; zaten hazırsa bir şey yapmaz).
if [ ! -f third-party/chiaki-ng/CMakeLists.txt ] || [ "$MODE" != dry ]; then
  git submodule update --init --depth 1 third-party/chiaki-ng
  git -C third-party/chiaki-ng submodule update --init --depth 1 third-party/nanopb third-party/jerasure third-party/gf-complete third-party/curl
  # Yamalar birbirinin bağlamını değiştirdiği için patch-chiaki.sh ikinci kez çalışınca hata verir;
  # alt modül temizse yamalanır, değişiklik varsa daha önce yamalanmış sayılır.
  if git -C third-party/chiaki-ng diff --quiet; then
    sh scripts/patch-chiaki.sh >/dev/null
  else
    echo "chiaki-ng zaten yamalı; yamalar atlandı."
  fi
fi

RSYNC_OPTS="-azR --delete --delete-excluded --human-readable
  --exclude=.git --exclude=bin/ --exclude=obj/ --exclude=node_modules/ --exclude=windows/xbox-bridge/dist/
  --exclude=third-party/build/ --exclude=*.user --exclude=.vs/"
# --delete -R ile yalnız gönderilen klasörlerin içinde siler; sunucudaki linux/.env ve diğer dosyalar kalır.
# shellcheck disable=SC2086
if [ "$MODE" = dry ]; then
  rsync $RSYNC_OPTS --dry-run --stats $PATHS "$TARGET:$REMOTE_DIR/" | tail -15
  exit 0
fi
remote "mkdir -p '$REMOTE_DIR'"
# shellcheck disable=SC2086
rsync $RSYNC_OPTS $PATHS "$TARGET:$REMOTE_DIR/"
echo "Kaynaklar eşitlendi: $TARGET:$REMOTE_DIR"

if [ "$MODE" = test ]; then
  # Test aşaması testler geçmezse derlenmez; çıkış kodu korunur, özet ve hatalar gösterilir.
  remote "cd '$REMOTE_DIR'
    docker build -f linux/Dockerfile --target test --progress=plain -t $IMAGE:test . > /tmp/couchsubs-test.log 2>&1
    status=\$?
    grep -E 'Passed!|Failed!|\\[FAIL\\]|error CS|Assert' /tmp/couchsubs-test.log | sed 's/^#[0-9]* [0-9.]* //' | tail -40
    [ \$status -eq 0 ] && echo 'Testler geçti.' || echo \"Testler geçmedi (ayrıntı sunucuda: /tmp/couchsubs-test.log)\"
    docker image rm $IMAGE:test >/dev/null 2>&1
    exit \$status"
  exit $?
fi

# Derlenen imaj öncekinden farklıysa önceki "previous" olarak saklanır (--rollback). Aynı kaynakla yeniden çalıştırmak
# önbellekten aynı imajı verir; bir şey değişmez.
remote "set -e; cd '$REMOTE_DIR'
  # Eski imaj derlemeden önce adla tutulur (containerd imaj deposunda etiketi kalkan imaj kimliğiyle etiketlenemez).
  old=\$(docker image inspect -f '{{.Id}}' $IMAGE:latest 2>/dev/null || true)
  [ -n \"\$old\" ] && docker tag $IMAGE:latest $IMAGE:old
  # --provenance=false: her derlemede zaman damgalı kanıt eklenmesin; kaynak aynıysa imaj kimliği de aynı kalır.
  docker build --provenance=false -f linux/Dockerfile -t $IMAGE:latest --build-arg COUCHSUBS_TV_RELEASE='${COUCHSUBS_TV_RELEASE:-latest}' .
  new=\$(docker image inspect -f '{{.Id}}' $IMAGE:latest)
  if [ -n \"\$old\" ]; then
    if [ \"\$old\" != \"\$new\" ]; then docker tag $IMAGE:old $IMAGE:previous; echo 'Önceki imaj: $IMAGE:previous'; fi
    docker image rm $IMAGE:old >/dev/null
  fi
  touch linux/.env
  docker compose -f linux/compose.yml up -d --no-build
  docker image prune -f >/dev/null
  docker compose -f linux/compose.yml ps"
HOST=${TARGET#*@}
echo "Panel: http://$HOST:8788"

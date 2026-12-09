#!/bin/sh
# SPDX-License-Identifier: AGPL-3.0-only
# Ev sunucusunu CouchSubs için bir kez hazırlar (Ubuntu Server 24.04). Sunucuda çalışır; geliştirme makinesinden:
#   ./linux/deploy.sh kullanici@sunucu --setup
# Yaptıkları (yeniden çalıştırmak güvenli):
#   1. Docker Engine, compose ve buildx eklentileri (Ubuntu'nun kendi paketleri: docker.io, docker-compose-v2, docker-buildx).
#   2. Kullanıcıyı docker grubuna ekler (sudo'suz docker; yeni SSH oturumunda geçerli olur).
#   3. Docker'ı açılışta başlatır (konteyner restart: unless-stopped ile kendisi döner).
#   4. ufw etkinse: 8787 (TV uygulaması) ve 8788 (panel) yalnız ev ağına açılır. Konsol/TV araması ve yayın UDP'si için
#      ev ağından gelen UDP'ye de izin verilir (yanıtlar yayın/çoklu yayın isteğine geldiği için durum izleme onları tanımaz).
set -eu
[ "$(id -u)" -eq 0 ] && SUDO="" || SUDO=sudo
USER_NAME=${SUDO_USER:-$(id -un)}

if ! grep -q '^ID=ubuntu' /etc/os-release 2>/dev/null; then
  echo "Uyarı: bu betik Ubuntu için yazıldı; başka dağıtımda Docker'ı kendiniz kurun." >&2
fi

echo "== Docker"
if command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1 && docker buildx version >/dev/null 2>&1; then
  echo "Docker zaten kurulu: $(docker --version)"
else
  $SUDO apt-get update -qq
  $SUDO env DEBIAN_FRONTEND=noninteractive apt-get install -y -qq docker.io docker-compose-v2 docker-buildx rsync >/dev/null
  echo "Kuruldu: $(docker --version)"
fi
command -v rsync >/dev/null 2>&1 || $SUDO env DEBIAN_FRONTEND=noninteractive apt-get install -y -qq rsync >/dev/null

echo "== Açılışta başlatma"
$SUDO systemctl enable --now docker.service containerd.service >/dev/null 2>&1 || $SUDO systemctl enable --now docker.service
systemctl is-enabled docker.service

echo "== docker grubu"
if id -nG "$USER_NAME" | tr ' ' '\n' | grep -qx docker; then
  echo "$USER_NAME zaten docker grubunda"
else
  $SUDO usermod -aG docker "$USER_NAME"
  echo "$USER_NAME docker grubuna eklendi: SSH oturumunu kapatıp yeniden bağlanın."
fi

echo "== Güvenlik duvarı (ufw)"
if command -v ufw >/dev/null 2>&1 && $SUDO ufw status | grep -q '^Status: active'; then
  # Varsayılan rotanın arayüzündeki yerel alt ağ (ör. 192.168.1.0/24).
  IFACE=$(ip -o route show default | awk '{print $5; exit}')
  SUBNET=$(ip -o -f inet route show dev "$IFACE" proto kernel scope link | awk '{print $1; exit}')
  if [ -z "$SUBNET" ]; then
    echo "Yerel alt ağ bulunamadı; ufw kuralları eklenmedi." >&2
  else
    $SUDO ufw allow from "$SUBNET" to any port 8787,8788 proto tcp comment 'CouchSubs panel ve TV' >/dev/null
    $SUDO ufw allow from "$SUBNET" proto udp comment 'CouchSubs konsol/TV aramasi ve yayin' >/dev/null
    echo "ufw: $SUBNET için 8787, 8788/tcp ve UDP açıldı"
  fi
else
  echo "ufw etkin değil; bir şey yapılmadı."
fi

echo "== Bitti. Sıradaki adım geliştirme makinesinde: ./linux/deploy.sh $USER_NAME@<sunucu>"

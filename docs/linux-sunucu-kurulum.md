# Ev sunucusuna kurulum (Linux, SSH)

Bu belge CouchSubs'ı sıfırdan, yalnız SSH erişimi olan bir ev sunucusuna kurmayı anlatır. Kurulum PS5 ya da Xbox için
yapılır; altyazılar TV uygulamasına Windows'takiyle aynı yoldan gider.

- **Sunucu:** Ubuntu Server 24.04, ekransız, GPU'suz eski bir dizüstü olabilir.
- **Bilgisayar:** geliştirme makinesi (Linux/macOS, `ssh` ve `rsync` kurulu).
- **Ev ağı:** konsol ve TV aynı ev ağında olmalı.

## Gerekenler

- **Sunucuya şifresiz SSH.** Bir kez `ssh-copy-id kullanici@sunucu` yeter.
- **Sunucunun ev ağında sabit bir IP'si.** Modemden DHCP rezervasyonu yapın; TV uygulaması sunucuyu bu adreste bulur.
- **Bellek.** Xbox kipinde CouchSubs ~1–1,2 GB kullanır (başsız Chromium ~0,7 GB). Pi-hole gibi başka bir hizmetle
  birlikte en az 2 GB RAM gerekir; 4 GB rahattır. PS5 kipinde Chromium açılmaz.
- **Disk.** İmaj ~2 GB, çeviri modeli ~530 MB; derleme sırasında ~4 GB boş yer gerekir.
- **Depo.** Bu depo (fork) bilgisayarda klonlu olmalı. Komutlar depo kökünde çalıştırılır.

## 1. Sunucuyu hazırlama (bir kez)

```bash
./linux/deploy.sh kullanici@192.168.1.50 --setup
```

Komut sudo parolasını sorar. Yaptıkları:

- Docker'ı Ubuntu paketleriyle kurar: `docker.io`, `docker-compose-v2`, `docker-buildx`.
- Kullanıcınızı `docker` grubuna ekler.
- Docker'ı açılışta başlatır.
- ufw açıksa 8787/8788 TCP'yi ve UDP'yi yalnız ev ağına açar. UDP, konsol ve TV araması ile yayın içindir.

Yeniden çalıştırmak güvenlidir. Bittiğinde **SSH oturumunu bir kez kapatıp açın**, yoksa docker grubu işlemez. Bunu
`ssh kullanici@sunucu docker ps` ile deneyin; hata vermemeli.

## 2. Kurma ve güncelleme

```bash
./linux/deploy.sh kullanici@192.168.1.50 --test   # ilk seferde: imajı ve testleri sunucunun kendisinde dener
./linux/deploy.sh kullanici@192.168.1.50          # kurar ya da günceller
```

`deploy.sh` sırasıyla şunları yapar:

1. Yerelde chiaki-ng alt modüllerini hazırlar.
2. Yalnız imaj için gerekenleri rsync ile `~/couchsubs`'a gönderir (~95 MB; `.git` ve derleme çıktıları hariç).
3. İmajı **sunucuda** derler. İlk derleme eski bir dizüstünde 20–40 dakika sürebilir; sonrakiler önbellekten hızlıdır.
4. `docker compose up -d` ile başlatır. Konteyner `restart: unless-stopped` ile sunucu yeniden açılınca kendisi döner.
   Veriler `couchsubs-data` biriminde durur ve güncellemede silinmez.

Güncellemek için aynı komutu yeniden çalıştırın. Kaynak değişmediyse imaj da değişmez.

## 3. Panel

Aynı ağdaki telefon ya da bilgisayardan `http://192.168.1.50:8788` adresini açın.

**Xbox için:**

1. Karşılama ekranında **Xbox**'ı seçip **Başla**'ya basın.
2. **Microsoft ile giriş yap**'a basın. Panel bir kod ve `microsoft.com/link` adresini gösterir. Adresi telefonda
   açın, kodu girin ve Xbox'ta kullandığınız Microsoft hesabıyla giriş yapın. Panel girişi kendisi fark eder.
3. **Xbox'ları getir** ile listeyi alın ve Xbox'ınızı seçin. Xbox'ta Ayarlar › Cihazlar ve bağlantılar ›
   Uzak özellikler açık olmalı.
4. TV, çeviri modeli ve deneme adımları PS5'teki gibidir.
5. Ana ekranda **Çeviriyi başlat**.

**Microsoft jetonu** yalnız sunucudaki `/data/secure.json`'da durur; dosyayı yalnız konteyner kullanıcısı okuyabilir.
Panelde **Microsoft hesabından çık** jetonu siler.

**Tanı:**

- **Bu bölgeyi şimdi oku:** Xbox'tan gelen son karede altyazı bölgesinin okunuşunu gösterir.
- **Günlük:** `[xbox]` satırlarını gösterir.

## 4. Ayarlar (sunucuda `~/couchsubs/linux/.env`)

```ini
# Xbox oyun sesi: off (varsayılan) | alsa | strip
COUCHSUBS_XBOX_AUDIO=off
# Xbox'tan istenen çözünürlük: 720 (varsayılan) | 1080
COUCHSUBS_XBOX_RESOLUTION=720
# Sunucu yeniden başlayınca çeviri kendiliğinden başlasın: 1 (konsolu uyandırır; varsayılan 0)
COUCHSUBS_AUTOSTART=0
# Gemini anahtarıyla çevrimiçi çeviride model; boş bırakılırsa ücretsiz katmanın en ucuzu (Flash-Lite)
# COUCHSUBS_GEMINI_MODEL=gemini-3.6-flash
```

Dosyayı değiştirdikten sonra `./linux/deploy.sh kullanici@sunucu` komutunu yeniden çalıştırın ya da sunucuda
`docker compose -f ~/couchsubs/linux/compose.yml up -d` deyin.

**Xbox ve TV sesi.** Xbox, uzaktan oynatma sürerken TV'nin sesini kapatır ve sesi bağlanan cihaza (bu sunucuya)
gönderir.

- `off`: ses hiçbir yerde çalmaz.
- `strip`: deneme. Xbox'a ses istemeyen bir teklif gider. Xbox TV sesini açık bırakırsa sorun çözülür; bırakmazsa
  `off` ile aynıdır. İlk denemede bunu deneyin ve sonucu not edin.
- `alsa`: ses sunucunun ses çıkışından çalar (ör. 3,5 mm → TV ya da ses çubuğunun AUX girişi). Ses görüntüden
  ~0,1–0,25 sn geride kalabilir. `linux/compose.yml`'deki `devices` ve `group_add` satırlarını açın.
- Sesi hiç etkilemeyen yol HDMI bölücü + USB yakalama kartıdır. Bunun için bir kaynak eklemek gerekir;
  `docs/linux-xbox-plan.md`'ye bakın.

## 5. Durum ve günlükler

```bash
./linux/couchsubs-logs.sh kullanici@sunucu            # uygulama günlüğü (canlı)
./linux/couchsubs-logs.sh kullanici@sunucu remoteplay # PS5/Xbox bağlantısının ayrıntılı günlüğü
./linux/couchsubs-logs.sh kullanici@sunucu status     # konteyner durumu, imajlar, bellek/CPU
ssh kullanici@sunucu docker exec linux-couchsubs-1 node /app/xbox-bench.cjs 720 30   # Xbox oynatıcısının bu sunucudaki maliyeti
```

## 6. Geri alma

Her başarılı güncellemeden önceki imaj `couchsubs-linux:previous` olarak saklanır.

```bash
./linux/deploy.sh kullanici@sunucu --rollback
```

Bu komut önceki imaja döner. Yeniden çalıştırmak ileri alır, çünkü iki imajın yeri değişir. Veriler (`couchsubs-data`)
iki yönde de korunur.

## 7. Sorunlar

| Belirti | Bakılacak yer |
|---|---|
| Panel açılmıyor | `./linux/couchsubs-logs.sh … status`; ufw açıksa `sudo ufw status` (8788 ev ağına açık mı) |
| Xbox listesi boş | Xbox'ta Uzak özellikler açık mı, aynı Microsoft hesabı mı |
| "Xbox başka bir uzak oturumda" | Xbox aynı anda tek uzaktan oynatma bağlantısına izin verir: telefonda ya da PC'de açık Xbox uygulamasını kapatın |
| Görüntü gelmiyor | `remoteplay` günlüğünde `ilk kare` ve `SDP görüntü kodekleri` satırları; Xbox kablolu mu |
| Sunucu yavaş / bellek dolu | `status`; `COUCHSUBS_XBOX_RESOLUTION=720` |
| Docker grubu hatası (`permission denied … docker.sock`) | SSH'den çıkıp yeniden bağlanın |

## Kaldırma

```bash
ssh kullanici@sunucu 'docker compose -f ~/couchsubs/linux/compose.yml down && docker image rm couchsubs-linux:latest couchsubs-linux:previous; rm -rf ~/couchsubs'
# Veriler de silinsin (hesaplar, TV anahtarı, model): docker volume rm linux_couchsubs-data
```

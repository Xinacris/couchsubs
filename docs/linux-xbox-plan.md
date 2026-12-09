# Linux sunucusunda Xbox (ev konsolu uzaktan oynatma): plan

Durum: plan (Aşama 1). Kod yazılmadı. Fork: `Xinacris/couchsubs`, dal `feat/linux-xbox`.

## Bugün ne var

- **Ortak denetleyici hazır.** `AppController` Xbox'ı zaten yürütüyor: konsol türü seçimi (`SetConsoleKind`), Microsoft
  cihaz kodu girişi (`BeginXboxLoginAsync` / `CompleteXboxLoginAsync`), Xbox listesi ve seçimi, jeton yenileme
  (`TokenUpdated`), `StoreKeys.XboxToken` / `XboxConsole` ile `IAppStore`'a kayıt, oturum açma/durdurma, hata metinleri
  (`XboxStop.Message`, `XboxEndCauses`). Bunların hepsi `IAppServices.Xbox` (`IXboxService`) null olmayınca açılır.
  Linux'ta `LinuxServices.Xbox` null olduğu için Xbox görünmüyor.
- **Windows'ta `IXboxService`** iki parçadır:
  - `XboxBridge` + `XboxService` (`CouchSubs.App/Services/XboxBridge.cs`): `xbox-bridge/bridge.cjs`'i Node ile açar ve
    JSON satırlarıyla konuşur. Giriş, liste, oturum açma, durum, SDP/ICE, canlı tutma, eski oturumu kapatma (`start`
    önce `staleSessionId`'yi kapatır) ve kapanışta `shutdown` burada. WPF'e bağlı değil, yalnız `Localizer`,
    `SubtitleLog`, `ChildProcessGuard`, `XboxStop`, `XboxCloseWait` kullanıyor; hepsi Core/Shell'de ve platformdan bağımsız.
    `node.exe` yoksa `node`'a düşüyor.
  - `XboxStreamSession` (`CouchSubs.App/Services/XboxStreamSession.cs`, 864 satır): `player.html`'i ekran dışı bir WPF
    penceresindeki WebView2'de açar. WPF'e sıkı bağlı (`DispatcherTimer`, `Window`, `CoreWebView2SharedBuffer`,
    `JpegBitmapDecoder`). Karar kuralları zaten Shell'de: `XboxRetryPlan`, `XboxFirstFrameWatch`, `XboxPictureWatch`,
    `XboxKeepalive`, `XboxConnectWatch`, `XboxStreamStats`, `XboxInputMessage`, `XboxSdp`, `XboxPlayerPipe`,
    `XboxCloseWait`, `XboxStop`, `XboxEndCauses`.
- **`player.html`** yalnız şu WebView2 arayüzlerine bağlı:
  - `window.chrome.webview.postMessage(obj)`: sayfadan uygulamaya.
  - `window.chrome.webview.addEventListener('message', e => e.data)`: uygulamadan sayfaya.
  - `addEventListener('sharedbufferreceived', e => e.getBuffer())`: isteğe bağlı. Gelmezse kareler base64 data URL olarak
    gider (eski yol, sayfada hâlâ duruyor).
  - Sanal ana bilgisayar adı `https://couchsubs-xbox.local/` (güvenli kaynak) ve otomatik oynatma izni.
  Geri kalanı standart web API'leri: WebRTC, `requestVideoFrameCallback`, `createImageBitmap`, Worker + `OffscreenCanvas`.
- **Mac/iPhone ve Android** WebView kullanmıyor: Google WebRTC kitaplığıyla yerel olarak bağlanıp xCloud veri
  kanallarını (control, input + kare onayları, message el sıkışması, boşta uyarısına kumanda dokunuşu) kendileri yazıyor
  (`remoteplay/Sources/XboxStream`, `core/Sources/CouchSubsCore/Xbox`, Android `xbox/`).

## Seçenek (a): bridge.cjs + player.html başsız Chromium'da

**Yapı.** `bridge.cjs` hiç değişmeden Node ile çalışır (giriş/sinyalleşme). `player.html` hiç değişmeden başsız
Chromium'da açılır. Tarayıcıyı .NET'ten **Microsoft.Playwright** sürer. Bir başlangıç betiği (`AddInitScript`)
`window.chrome.webview`'ın taklidini kurar:

- Sayfadan uygulamaya: `postMessage` → `page.ExposeBindingAsync("__couchsubsPost")`.
- Uygulamadan sayfaya: `page.EvaluateAsync` ile bir `EventTarget`'ta `message` olayı.
- `sharedbufferreceived` hiç gelmez, kareler base64 JPEG olarak gelir.
- `https://couchsubs-xbox.local/*` istekleri `page.RouteAsync` ile görüntü kalıbındaki `xbox-bridge/` klasöründen
  karşılanır. Bu güvenli bir kaynak sayılır ve dışarıya istek gitmez.
- Otomatik oynatma için `--autoplay-policy=no-user-gesture-required`.

**Kontrol edildi** (bu makinede, Playwright `chromium_headless_shell-1248` = HeadlessChrome 153 ve tam Chromium build'i):

- `RTCRtpReceiver.getCapabilities('video')` hem H264 hem VP8/VP9/AV1 içeriyor.
- WebRTC geri döngüsünde yalnız H264 seçtirildi ve SDP'de `H264/90000` anlaşıldı. Alıcı 5 sn'de **295 kare çözdü**;
  `requestVideoFrameCallback` var.
- `createImageBitmap` + `OffscreenCanvas.convertToBlob('image/jpeg', 0.8)` Worker'da çalışıyor.
- Yani eski inanışın tersine Playwright'ın kendi Chromium'u H.264'ü WebRTC'de çözüyor. Chrome kanalına (yalnız amd64,
  Google deposu) gerek yok. Sabitlenmiş bir Playwright sürümünün **headless shell**'i yeterli ve daha hafif. Docker'da
  `playwright install --with-deps chromium-headless-shell` ile kurulur.

**İşlemci maliyeti (eski dizüstü, GPU yok).** Hesap, gerçek Xbox'la ölçülmedi:

- **H.264 yazılımla çözme.** Konsol akışı `X-MS-Device-Info` içinde 1920×1080 ister (bridge.cjs). 1080p60 H.264'ü
  yazılımla çözmek 2–4 çekirdekli eski bir i5'te yaklaşık 0,5–1 çekirdek tutar. En büyük kalem bu.
- **Kare alma.** 1280 genişliğe küçültme ve JPEG: kare başına ~10–25 ms, en çok 10 kare/sn (`FrameCadence`; işlemci
  doluysa seyrekleşir). Yaklaşık 0,1–0,25 çekirdek.
- **Base64'ün CDP üstünden taşınması.** 1280×720 JPEG ~80–150 KB, 10 kare/sn'de ~1,5 MB/sn: önemsiz.
- **.NET'te JPEG çözme.** Windows WPF `JpegBitmapDecoder` kullanıyor. Linux'ta yeni bağımlılık eklemeden
  **Leptonica** (`pixReadMem`) kullanılır: `libtesseract5` zaten `liblept5`'i ve libjpeg'i getiriyor. ~5–10 ms.
- **Bellek ve imaj.** Chromium ~250–400 MB bellek. İmaj ~+450 MB (headless shell + sistem kitaplıkları + Node 22 +
  Playwright sürücüsü).
- **Kısma (yapıldı).** Konsoldan 720p istenir: `COUCHSUBS_XBOX_RESOLUTION=720`, varsayılan; `1080` seçilebilir.
  bridge.cjs değişmez. Linux'a özgü `xbox-resolution.cjs`, `NODE_OPTIONS=--require` ile köprüden önce yüklenir ve
  `X-MS-Device-Info` başlığındaki `displayInfo` boyutunu değiştirir. Xbox'ın ev yayınında bu boyutu izlediği
  varsayımdır: xCloud tarayıcı istemcileri böyle davranır. İlk gerçek bağlantıda günlükteki
  `ilk kare WxH` satırından doğrulanır.

**Ölçüm (Aşama 2, `linux/xbox-bench.cjs`).** Xbox yerine bir tarayıcı H.264 WebRTC yayını gönderdi. Ayrı bir başsız
Chromium player.html'in yaptığını yaptı: çözme, saniyede 10 kare 1280 genişliğe küçültme, Worker'da JPEG ve base64
taşıma. Yalnız alıcının süreç ağacı ölçüldü. Ortam: Ryzen 5 5500, `taskset` ile 2 çekirdeğe sınırlı.

| Akış | Çözülen | Alınan kare | Alıcı CPU | Alıcı bellek (PSS) |
|---|---|---|---|---|
| 1280×720 60 kare/sn | 60 kare/sn | 10 kare/sn, ~40 KB base64 | 0,29 çekirdek | ~660 MB (90 sn'de en çok 708 MB, büyümüyor) |
| 1920×1080 60 kare/sn | ~49 kare/sn (2 çekirdek yetmedi) | 10 kare/sn | 0,65 çekirdek | ~740 MB |

Belleğin çoğu renderer'da (~360 MB: WebRTC jitter buffer, video kareleri, V8). Sunucunun geri kalanı da eklenince Xbox
kipinde toplam bellek yaklaşık **1–1,2 GB** olur: .NET sunucusu, OCR ve çeviri modeli (~250–400 MB), Playwright
sürücüsü (Node, ~60 MB) ve köprü (Node, ~60 MB). Pi-hole'la birlikte en az 2 GB RAM gerekir; 4 GB rahattır.

Eski bir dizüstü çekirdeği bu Ryzen çekirdeğinin yarısı ile üçte biri arasında güçtedir. Bu yüzden beklenen yük
720p'de ~0,6–1, 1080p'de ~1,5–2 çekirdektir; varsayılan 720p bu yüzden. Ölçüm sunucuda yinelenebilir:
`docker exec couchsubs node /app/xbox-bench.cjs 720 30`.

**Artılar.** Windows'ta sahada kanıtlanmış aynı oynatıcı ve aynı sinyalleşme kullanılır. Boşta uyarısına dokunuş, kare
onayları ve kanal günlükleri bedavaya gelir. Windows'la davranış farkı en az olur. Ortak koda dokunulmaz. Yukarı akıştaki
düzeltmeler (`player.html`, `bridge.cjs`) birleştirmeyle gelir.

**Eksiler.** İmaj büyür. Chromium'un bağımlılığı bir katman daha ekler. İşlemci yükü (b)'den yüksektir.

## Seçenek (b): .NET'te yerel WebRTC (SIPSorcery) + couchsubs_native.so FFmpeg

**Yapı.** bridge.cjs yalnız giriş ve sinyalleşme için kalır. Görüntü yolu şöyle:

- SIPSorcery ICE + DTLS + SRTP + SCTP veri kanallarını kurar.
- H.264 RTP paketleri açılır ve PS5'in kullandığı `couchsubs_native.so` FFmpeg çözücüsüne verilir. Bu çözücü zaten
  BGRA kare üretiyor; JPEG gidiş-dönüşü olmaz.

**Yazılması gerekenler.** xCloud veri kanalı protokolünün tamamı:

- control (yetki, anahtar kare isteği)
- input (16 ms'de bir kare onayı; gitmezse Xbox ~60 sn'de görüntüyü keser, #403/#530)
- message el sıkışması (HandshakeAck) ve `serverInitiatedDisconnect` / boşta uyarısı yanıtı
- chat yeniden anlaşması
- Teredo ICE genişletmesi bridge'te zaten var.

Mac/Android'de bu, Swift/Kotlin'de birkaç bin satır. C#'a üçüncü kopya olurdu; "mantığı çoğaltma" kuralına aykırı.

**Riskler.**

- SIPSorcery'nin SCTP/DTLS'inin Xbox'la uyumu hiç denenmedi.
- Jitter buffer, NACK/PLI ve kayıp paket davranışı OCR'ı bozan kare hataları verebilir. Chromium'un hazır yığını bunları
  çözüyor.
- Gerçek Xbox olmadan hiçbir parçası doğrulanamaz.
- İş haftalar sürer.

**Artı.** En düşük işlemci (tek çözme, JPEG yok) ve küçük imaj.

## Karar: (a)

(a) seçiliyor. (b)'nin tek kazancı işlemci. Bedeli ise denenmemiş bir WebRTC yığını ve protokolün üçüncü kez
yazılması. Gerçek cihazla ölçümde işlemci yetmezse önce 720p isteği ve kare sıklığı denenir; (b) ancak ondan sonra
yeniden düşünülür.

## (a)'nın Linux'taki parçaları (yeni dosyalar `linux/` altında)

| Parça | Nasıl |
|---|---|
| `XboxService` + `XboxBridge` | Windows'taki `XboxBridge.cs` **kopyalanmaz**, Linux projesine `<Compile Include=... Link=...>` ile bağlanır. Dosyada değişiklik yok. |
| `LinuxXboxStreamSession` | `IStreamSession`. Windows'taki oturum döngüsünün Linux karşılığı. Karar kurallarının hepsi Shell'deki sınıflardan; yalnız akış düzeni (döngü, zamanlayıcılar, mesaj anahtarı) Linux'a özgü. WPF `DispatcherTimer` yerine `PeriodicTimer`, WebView2 yerine aşağıdaki sunucu. |
| `PlaywrightPlayerHost` | Chromium'u açar/kapatır, `chrome.webview` taklidini kurar, `couchsubs-xbox.local`'i sunar, mesajları oturuma iletir. Oturum bunu bir arayüz (`IXboxPlayerHost`) üstünden kullanır; testlerde sahtesi takılır. |
| JPEG → `Frame` | Leptonica `pixReadMem` → 32 bit → BGRA (`TesseractReader`'ın yükleyicisiyle aynı yöntem). |
| `LinuxServices.Xbox` | `XboxService` örneği. Node ya da `bridge.cjs` yoksa null kalır ve Xbox panelde görünmez. |
| Panel | Karşılama adımında PS5/Xbox seçimi. Ardından Microsoft girişi: kod + adres gösterilir, arka planda `CompleteXboxLoginAsync`, panel `hasXboxAccount`'u yoklar. Sonra Xbox listesi ve seçimi. Ayrıca Microsoft'tan çıkış. Hata metinleri denetleyiciden aynen gelir. |
| Kapanış | `ApplicationStopping` → `XboxService.Dispose` (`shutdown`: açık ve eski oturumlar Xbox'ta kapatılır). compose'ta `stop_grace_period: 30s`. |
| Docker | Yeni `xbox` aşaması: `npm ci` + esbuild ile `bridge.cjs` derlenir, `player.js` kopyalanır. Çalışma imajına Node 22 (resmi `node:22` imajından kopya), Playwright .NET sürücüsü ve headless shell eklenir. |

**Ortak dosyalarda değişiklik:** yok (hedef). Gerekirse en fazla bir-iki satırlık kanca; her biri kendi commit'inde ve
gerekçesiyle.

**Ortak koddan hazır gelenler:**

- Eski oturumu başlamadan kapatma: `bridge.cjs start` → `staleSessionId`.
- Görüntü düşünce yeniden bağlanma: `XboxPictureWatch` + `XboxRetryPlan`.
- Durdurmada kaynakları bırakma: oynatıcıya `stop`, 300 ms, tarayıcı kapanır, `bridge stop` (DELETE).
- Uygulama kapanınca `shutdown`.

**"Bu bölgeyi şimdi oku" ve günlük.** Xbox kareleri `FrameReceived` ile aynı okuma hattına girer.
`controller.LastFrame` dolar, `/api/frame.png` ve `/api/read-test` değişmeden çalışır. `[Xbox]` satırları
`SubtitleLog` / `Log.Tail()` ile panelin günlüğüne gelir.

**`COUCHSUBS_AUTOSTART`** değişmiyor. Yalnız `=1` iken başlatır. Xbox'ta `start` (`/v5/sessions/home/play`) uykudaki
konsolu uyandırır; bu yüzden varsayılan kapalı kalır.

## Ses: Xbox TV'yi susturuyor (#379)

Bugün her platform aynı şeyi yapıyor:

- Xbox, uzaktan oynatma sürerken HDMI sesini keser ve sesi bağlanan cihaza gönderir.
- Windows (`XboxAudioOnComputer`, varsayılan açık; `player.html` ses öğesini açar), Mac (WebRTC'nin varsayılan ses
  birimi), iPhone (`XboxPlayoutDevice`) ve Android (`xboxAudioOnDevice`) sesi **cihazın kendi hoparlöründen** çalar.
- Ayar kapatılırsa ses hiçbir yerde çalmaz.
- TV'nin sesini geri getiren bir yol hiçbir platformda yok.

Ekransız sunucuda "cihazın kendi hoparlörü" pratikte yok. Yazılımla **kesin** bir çözüm bilmiyorum. Seçenekler:

1. **Sunucunun ses çıkışından çalmak** (ALSA, konteynere `/dev/snd`). Dizüstünün 3,5 mm çıkışı TV'nin ya da ses
   çubuğunun AUX girişine bağlanır. Ses resimden ~100–250 ms geride kalır (ağ + jitter buffer); dudak senkronu fark
   edilir. TV'de AUX girişi olmalı (çoğu LG'de yok, optik var). Kod: Chromium'a ALSA çıkışı ve
   `XboxAudioOnComputer=true`.
2. **Sesi TV uygulamasına akıtmak.** webOS uygulaması sesi altyazı sunucusundan çalar. TV uygulamasının (ortak kod)
   değişmesi gerekir ve aynı gecikme sorunu var. Bu iş için büyük.
3. **HDMI bölücü + USB yakalama kartı (önerilen sağlam yol).** Xbox → bölücü → TV ve yakalama kartı → sunucu.
   - CouchSubs Xbox'a hiç bağlanmaz. TV sesi hiç kesilmez, tek oturum sınırı ve Microsoft girişi de olmaz.
   - Windows/Mac'teki `XboxFrameSource.CaptureWindow`'un Linux karşılığı olur: V4L2'den kare. Yeni ama küçük bir
     parça; FFmpeg zaten imajda.
   - Donanım ~20–30 €. Xbox'ta HDCP'nin kapatılması gerekir (Ayarlar › Genel › TV ve ekran seçenekleri › Video
     modları › HDCP'ye izin ver). Senin konsolunda doğrulanmalı.
4. **Deneme: sessiz teklif.** Linux'ta SDP teklifinin ses bölümü `inactive` yapılır. Satır silinmez, çünkü yanıtın
   m= satırları yerel teklifle aynı olmalı (`sdp` RPC'si
   .NET'ten geçtiği için ortak koda dokunmadan yapılabilir). Xbox'ın teklifi reddedip reddetmediği ve HDMI sesini
   açık bırakıp bırakmadığı **bilinmiyor**. İlk Xbox denemesinde 5 dakikada sınanabilir; işe yararsa en iyisi bu.

**Seçilen (onaylandı).** Görüntü kaynağı takılabilir: `ICaptureSource` / `CaptureSources` (linux/), denetleyicinin
"seçilen pencere" yolu. İleride bir V4L2 yakalama kartı kaynağı Xbox yayın yoluna dokunmadan eklenir.

**Önerim.** (a)'yı ses modu ortam değişkeniyle kurarım: `COUCHSUBS_XBOX_AUDIO=off|alsa|strip`. Varsayılan `off`
olur (Windows'ta ayar kapalıyken olanla aynı). `strip` denemesini ilk gerçek testte yaparız. İşe yaramazsa kalıcı yol
3 (yakalama kartı) ya da 1 (AUX) olur; bunu donanımına göre sen seçersin.

## Gizlilik

- **Ortak havuz ve kullanım istatistikleri.** `LinuxServices` `Pool` ve `Usage`'ı vermiyor (varsayılan null), yani
  Linux sürümü bugün ikisini de **hiç göndermiyor**. Bu fork'ta öyle kalır. İstenirse `COUCHSUBS_SHARE_POOL=1` /
  `COUCHSUBS_USAGE=1` ile açılan bağlantı ayrı bir commit'te eklenir; varsayılan kapalı.
- **Yeni dış adresler.** Yalnız bridge.cjs'in Windows'ta zaten konuştukları: xal-node / Microsoft girişi
  (`login.live.com`, `login.microsoftonline.com`), Xbox Live kimlik (`*.auth.xboxlive.com`, `sisu.xboxlive.com`),
  xHome (`*.gssv-play-prod.xboxlive.com`), konsol listesi (`xccs.xboxlive.com`).
- **STUN.** Paketteki xCloudPlayer `stun.l.google.com` / `stun1.l.google.com` kullanır; Windows bunlara gider.
  Linux taklidi `iceServers`'ı boşaltır, yani Linux sürümü Windows'tan bir dış adres eksik konuşur.
- **Chromium.** Playwright'ın varsayılan bayrakları arka plan ağını, bileşen güncellemesini ve eşitlemeyi kapatır.
  Ek olarak sayfa yalnız `couchsubs-xbox.local`'e gidebilir (Route ile geri kalan HTTP engellenir).
  `RTCPeerConnection` yapılandırmasına `iceServers: []` zorlanır ki dış STUN'a gidilmesin. Bunun Xbox'ın ev ağı
  bağlantısını bozmadığı (LAN'da host adayları yeter) ilk testte doğrulanmalı.
- **Jetonlar.** Yalnız `FileAppStore` (`secure.json`, 0600). `bridge.cjs` zaten `MemoryStore` ile dosyaya yazmıyor.
  Chromium profili geçici klasörde açılır ve oturum bitince silinir; jeton tarayıcıya hiç girmez (`PlayerCommands`
  yalnız sdp/chatSdp/ice).

## Test (Aşama 3)

`linux/CouchSubs.Linux.Tests` (xUnit) altında:

- Kare taşıma: base64 / data URL → JPEG → BGRA, boyut ve adım; bozuk kare akışı durdurmaz.
- Oturum aç/kapa: sahte `IXboxPlayerHost` + sahte bridge.
  - `start` → `status` (Provisioned) → oynatıcı → `firstFrame` → Streaming → `Stop` → oynatıcıya `stop` → `bridge
    stop`.
  - `closedStale` günlüğü.
  - Peş peşe iki oturumda ikincinin birincinin kapanışını beklemesi.
- Jeton deposu: `XboxToken` / `XboxConsole` `secure.json`'a 0600 ile yazılır, başka dosya oluşmaz.
- `chrome.webview` taklidi: Node ile başsız Chromium'da çalıştırılan küçük bir sayfa testi (tarayıcı yoksa atlanır).

**Bu makinede `dotnet` ve `docker` yok.** Testi çalıştırmak için .NET 10 SDK'yı kullanıcı klasörüne
(`~/.dotnet`, Microsoft'un `dotnet-install.sh`'i) kurmayı ya da testleri sunucuda Docker `test` aşamasıyla koşmayı
öneriyorum.

## Dağıtım (Aşama 4)

- **`linux/deploy.sh user@host`:**
  - Yerelde alt modüller hazırlanır ve `patch-chiaki.sh` çalışır (zaten uygulanmışsa atlar).
  - rsync gerekli kaynakları gönderir: `.git`, `bin/obj`, `dist`, `node_modules`, `graphify-out` hariç.
  - Sunucuda eski imaj `couchsubs-linux:previous` olarak etiketlenir, sonra `docker build` ve `docker compose up -d`.
  - Tekrar çalıştırılabilir. `--rollback` önceki imaja döner.
- **`linux/server-setup.sh`:** Docker Engine + compose eklentisi (Docker'ın resmi apt deposu), docker grubu,
  `systemctl enable docker`. ufw etkinse 8787/8788 yalnız LAN alt ağına açılır.
- **compose:** `restart: unless-stopped`, `network_mode: host`, `couchsubs-data` birimi (zaten var) ve
  `stop_grace_period`.
- **`linux/couchsubs-logs.sh`** ve **`docs/linux-sunucu-kurulum.md`** (Türkçe; durum, güncelleme, geri alma).

## PS5 kullanıcıları için değişen

- Karşılama adımında konsol türü seçimi görünür; varsayılan PS5, akış aynı.
- İmaj büyür (~+450 MB) ve ilk derleme uzar.
- `stop_grace_period` kapanışı en çok 30 sn uzatabilir; yalnız açık Xbox oturumu varsa beklenir.
- Bunlar dışında PS5 kodunda değişiklik yok.

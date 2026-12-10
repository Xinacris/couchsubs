# SPDX-License-Identifier: AGPL-3.0-only
# CouchSubs Linux sunucusu. Depo kökünden derlenir (linux/build.sh alt modülleri hazırlayıp bunu çağırır):
#   docker build -f linux/Dockerfile -t couchsubs-linux .
# Aşamalar: LG TV paketi → yerel kütüphane (libchiaki + FFmpeg) → Xbox köprüsü → .NET yayını → çalışma imajı.
# Testler: docker build -f linux/Dockerfile --target test .   (sunucuda: linux/deploy.sh --test)
# Bütün aşamalar Ubuntu 24.04 (noble) tabanlıdır; yerel kütüphane derlendiği dağıtımın FFmpeg'ine bağlanır.

# --- LG webOS TV uygulaması (.ipk); sunucu bunu geliştirici modu açık TV'ye kendisi kurar ---
FROM node:22-slim AS tv
RUN npm install -g @webos-tools/cli >/dev/null
WORKDIR /src
COPY tv-webos tv-webos
RUN mkdir -p dist/tv-app && ares-package tv-webos -o dist/tv-app -n && ls -l dist/tv-app

# --- Android TV uygulaması (.apk); sunucu bunu hata ayıklaması açık TV'ye ADB ile kurar (#617) ---
# APK sürüm anahtarıyla imzalı olduğu için burada derlenmez: GitHub sürümünden SHA256SUMS.txt ile denetlenerek indirilir.
# COUCHSUBS_TV_RELEASE: sürüm etiketi (ör. v0.1.0-beta.60), "latest" (varsayılan) ya da "none" (APK'sız imaj).
FROM python:3.12-slim AS androidtv
ARG COUCHSUBS_TV_RELEASE=latest
COPY linux/fetch-androidtv-apk.py /fetch.py
RUN python3 -I /fetch.py /out/tv-app "$COUCHSUBS_TV_RELEASE" && ls -l /out/tv-app

# --- couchsubs_native.so: libchiaki + FFmpeg h264 çözücü üstünde düz C arayüzü ---
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS native
RUN apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --no-install-recommends \
      build-essential cmake ninja-build pkg-config nasm git \
      python3 python3-protobuf protobuf-compiler \
      libssl-dev libjson-c-dev libevent-dev libminiupnpc-dev zlib1g-dev \
      libavcodec-dev libswscale-dev libavutil-dev >/dev/null
WORKDIR /src
COPY third-party third-party
COPY windows/native windows/native
COPY remoteplay/Tests/RemotePlayTests/Fixtures/sample-1080p.h264 /tmp/sample.h264
RUN cmake -S windows/native -B /build -G Ninja -DCMAKE_BUILD_TYPE=Release >/dev/null \
 && cmake --build /build >/dev/null \
 && /build/couchsubs_native_test /tmp/sample.h264 \
 && strip /build/couchsubs_native.so && ls -l /build/couchsubs_native.so

# --- Xbox köprüsü (bridge.cjs + player.html/player.js); Windows'la aynı kaynak ve kilit dosyası ---
FROM node:22-slim AS xbox
WORKDIR /src/windows/xbox-bridge
COPY windows/xbox-bridge/package.json windows/xbox-bridge/package-lock.json ./
RUN npm ci --no-audit --no-fund >/dev/null
COPY windows/xbox-bridge ./
RUN npm run build >/dev/null && ls dist/bridge.cjs dist/player.html dist/player.js

# --- .NET uygulaması ---
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS app
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY design design
COPY core/Sources/CouchSubsCore/Resources core/Sources/CouchSubsCore/Resources
COPY mac/CouchSubs/Resources/Localizable.xcstrings mac/CouchSubs/Resources/Localizable.xcstrings
COPY windows/Directory.Build.props windows/Directory.Build.props
COPY windows/src windows/src
COPY linux/CouchSubs.Linux linux/CouchSubs.Linux
COPY --from=tv /src/dist/tv-app dist/tv-app
COPY --from=androidtv /out/tv-app dist/tv-app
COPY --from=native /build/couchsubs_native.so windows/native/bin/couchsubs_native.so
COPY --from=xbox /src/windows/xbox-bridge/dist windows/xbox-bridge/dist
RUN dotnet publish linux/CouchSubs.Linux -c Release -o /app --nologo -v q \
 && ls /app/couchsubs_native.so /app/tv-app/*.ipk /app/xbox-bridge/bridge.cjs /app/xbox-bridge/player.html /app/.playwright/node/*/node

# --- Testler (sunucuyla aynı ortam): yazı tanıma, Leptonica ve başsız Chromium kurulu; Xbox oynatıcı testi de çalışır ---
FROM app AS test
RUN apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --no-install-recommends \
      libtesseract5 tesseract-ocr-eng >/dev/null \
 && dotnet /app/couchsubs.dll --install-browser --with-deps >/dev/null
COPY linux/CouchSubs.Linux.Tests linux/CouchSubs.Linux.Tests
RUN ln -sf /app/.playwright/node/*/node /usr/local/bin/node \
 && COUCHSUBS_REQUIRE_NATIVE_TESTS=1 dotnet test linux/CouchSubs.Linux.Tests -c Release --nologo -v q

# --- Çalışma imajı ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
# FFmpeg ve libchiaki'nin çalışma zamanı kütüphaneleri, Tesseract (yazı tanıma), ssh-keygen (LG geliştirici anahtarı) ve libatomic (Xbox köprüsünün Node'u).
RUN apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --no-install-recommends \
      libavcodec60 libswscale7 libavutil58 libjson-c5 libminiupnpc17 libevent-2.1-7t64 libevent-pthreads-2.1-7t64 libssl3t64 zlib1g \
      libtesseract5 tesseract-ocr-eng openssh-client ca-certificates libatomic1 >/dev/null \
 && rm -rf /var/lib/apt/lists/*
COPY --from=app /app /app
# Ücretsiz (yerel) çeviri: Windows'taki gibi CTranslate2 Python alt sürecinde (windows/ct2/worker.py) çalışır.
# Sürümler sabit, tekerlek özetleri denetlenir; yalnız derleme sırasında PyPI'den iner.
COPY linux/ct2/requirements.txt /tmp/ct2-requirements.txt
COPY windows/ct2/worker.py /app/ct2/worker.py
RUN apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --no-install-recommends \
      python3 python3-venv >/dev/null \
 && rm -rf /var/lib/apt/lists/* \
 && python3 -m venv /app/ct2 \
 && /app/ct2/bin/pip install -q --no-cache-dir --require-hashes --only-binary=:all: -r /tmp/ct2-requirements.txt \
 && rm /tmp/ct2-requirements.txt \
 && /app/ct2/bin/python3 -c "import ctranslate2; print('ctranslate2', ctranslate2.__version__)"
# Xbox oynatıcısının bu sunucudaki CPU/bellek ölçümü: docker exec couchsubs node /app/xbox-bench.cjs 720 30
COPY linux/xbox-bench.cjs /app/xbox-bench.cjs
# Xbox: köprü (bridge.cjs) Playwright'ın getirdiği Node ile çalışır (ayrı Node kurulmaz); oynatıcı için başsız Chromium
# (Playwright'ın bu sürüme uyan "headless shell" derlemesi) ve sistem kitaplıkları. Tarayıcı profili her bağlantıda
# geçici klasörde açılır, kapanınca silinir.
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
# NuGet paketindeki Node yalnız sahibine çalıştırılabilir (0744) gelir; uygulama kullanıcısı da çalıştırabilsin.
RUN chmod 755 /app/.playwright/node/*/node && ln -s /app/.playwright/node/*/node /usr/local/bin/node && node --version \
 && dotnet /app/couchsubs.dll --install-browser --with-deps >/dev/null \
 && rm -rf /var/lib/apt/lists/* /root/.local/share/CouchSubs && ls /ms-playwright
# Eksik bir paylaşımlı kütüphane derleme sırasında yakalansın (çalışırken "PS5 kütüphanesi yok" demesin).
RUN if ldd /app/couchsubs_native.so | grep "not found"; then exit 1; fi \
 && mkdir -p /data && chown "$APP_UID" /data
# OMP_THREAD_LIMIT: Tesseract'ın OpenMP iş parçacıkları kısa satırlarda hız kazandırmaz, işlemciyi doldurur.
# COUCHSUBS_XBOX_AUDIO: off (varsayılan) | alsa | strip; COUCHSUBS_XBOX_RESOLUTION: 720 (varsayılan) | 1080.
ENV COUCHSUBS_DATA=/data \
    HOME=/data \
    OMP_THREAD_LIMIT=1
VOLUME /data
USER $APP_UID
WORKDIR /app
# Köprünün Node'u ve başsız Chromium uygulama kullanıcısıyla açılabiliyor mu (derleme adımları root çalışır, bunu yakalamaz).
RUN node -e "require('/app/.playwright/package').chromium.launch().then(b => b.close()).catch(e => { console.error(e); process.exit(1); })"
# 8788: panel, 8787: TV uygulamasının bağlandığı altyazı sunucusu (COUCHSUBS_SERVER_PORT ile değişir). PS5 ve TV'yi ağda bulabilmek için konteyner
# ev ağına doğrudan bağlı çalışmalıdır (docker run --network host; bkz. linux/compose.yml).
EXPOSE 8788 8787
ENTRYPOINT ["dotnet", "/app/couchsubs.dll"]

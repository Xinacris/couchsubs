// SPDX-License-Identifier: AGPL-3.0-only
// Xbox oynatıcısının bu makinedeki maliyeti, Xbox olmadan: bir tarayıcı H.264 WebRTC yayını gönderir (Xbox yerine),
// ayrı bir başsız Chromium player.html gibi çözer ve saniyede 10 kare 1280 genişliğe küçültüp Worker'da JPEG'e çevirir.
// Yalnız alıcı tarayıcının süreç ağacı ölçülür (CPU süresi, PSS bellek).
//   Sunucuda (konteynerde): docker exec couchsubs node /app/xbox-bench.cjs [720|1080] [saniye]
//   Geliştirmede:          node linux/xbox-bench.cjs 720 30 <playwright-core yolu>
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const height = Number(process.argv[2]) === 1080 ? 1080 : 720;
const width = height === 1080 ? 1920 : 1280;
const seconds = Number(process.argv[3]) || 30;
const playwrightPath = process.argv[4] || path.join(__dirname, '.playwright', 'package');
const { chromium } = require(playwrightPath);

const ticks = 100; // USER_HZ
function descendants(root) {
  const children = new Map();
  for (const pid of fs.readdirSync('/proc').filter(name => /^\d+$/.test(name))) {
    try {
      const stat = fs.readFileSync(`/proc/${pid}/stat`, 'utf8');
      const ppid = Number(stat.slice(stat.lastIndexOf(')') + 2).split(' ')[1]);
      if (!children.has(ppid)) children.set(ppid, []);
      children.get(ppid).push(Number(pid));
    } catch { /* süreç bitti */ }
  }
  const all = [root];
  for (let i = 0; i < all.length; i++) all.push(...(children.get(all[i]) || []));
  return all;
}
function sample(pids) {
  let cpu = 0, pss = 0;
  for (const pid of pids) {
    try {
      const stat = fs.readFileSync(`/proc/${pid}/stat`, 'utf8').slice(0).split(') ')[1].split(' ');
      cpu += Number(stat[11]) + Number(stat[12]);
      const rollup = fs.readFileSync(`/proc/${pid}/smaps_rollup`, 'utf8').match(/^Pss:\s+(\d+)/m);
      if (rollup) pss += Number(rollup[1]);
    } catch { /* süreç bitti */ }
  }
  return { cpu, pssMb: pss / 1024 };
}
function browserPid(marker) {
  for (const pid of fs.readdirSync('/proc').filter(name => /^\d+$/.test(name))) {
    try { if (fs.readFileSync(`/proc/${pid}/cmdline`, 'utf8').includes(marker) && !fs.readFileSync(`/proc/${pid}/cmdline`, 'utf8').includes('--type=')) return Number(pid); }
    catch { /* süreç bitti */ }
  }
  throw new Error('alıcı tarayıcı bulunamadı');
}

(async () => {
  const marker = '--couchsubs-bench-receiver';
  const sender = await chromium.launch({ args: ['--autoplay-policy=no-user-gesture-required'] });
  const extra = (process.env.COUCHSUBS_BENCH_ARGS || '').split(' ').filter(Boolean);
  const receiver = await chromium.launch({ args: ['--autoplay-policy=no-user-gesture-required', '--mute-audio', marker, ...extra] });
  const tx = await sender.newPage();
  const rx = await receiver.newPage();
  let frames = 0, bytes = 0;
  await rx.exposeFunction('__frame', size => { frames++; bytes += size; });

  await tx.evaluate(({ width, height }) => {
    const canvas = Object.assign(document.createElement('canvas'), { width, height });
    const g = canvas.getContext('2d');
    let n = 0;
    setInterval(() => {
      n++;
      g.fillStyle = `hsl(${n % 360},60%,40%)`; g.fillRect(0, 0, width, height);
      for (let i = 0; i < 40; i++) { g.fillStyle = `hsl(${(n * 7 + i * 30) % 360},70%,55%)`; g.fillRect((n * 9 + i * 97) % width, (i * 53) % height, 120, 90); }
      g.fillStyle = '#fff'; g.font = `${Math.round(height / 18)}px sans-serif`; g.fillText('We need to get out of here before sunrise ' + n, width * 0.1, height * 0.88);
    }, 16);
    window.pc = new RTCPeerConnection();
    window.gathered = new Promise(resolve => { const list = []; pc.onicecandidate = e => e.candidate ? list.push(e.candidate.toJSON()) : resolve(list); });
    const track = canvas.captureStream(60).getVideoTracks()[0];
    track.contentHint = 'motion';
    const transceiver = pc.addTransceiver(track, { direction: 'sendonly' });
    transceiver.setCodecPreferences(RTCRtpSender.getCapabilities('video').codecs.filter(c => c.mimeType === 'video/H264'));
    window.tune = async () => {
      const p = transceiver.sender.getParameters();
      p.degradationPreference = 'maintain-resolution';
      p.encodings[0].maxBitrate = 12_000_000;
      await transceiver.sender.setParameters(p);
    };
  }, { width, height });

  await rx.evaluate(() => {
    window.pc = new RTCPeerConnection();
    window.gathered = new Promise(resolve => { const list = []; pc.onicecandidate = e => e.candidate ? list.push(e.candidate.toJSON()) : resolve(list); });
    const video = document.createElement('video');
    video.muted = true; video.autoplay = true; document.body.append(video);
    pc.ontrack = e => { video.srcObject = new MediaStream([e.track]); video.play(); };
    // player.html ile aynı: 1280 genişliğe küçültme (createImageBitmap) + Worker'da OffscreenCanvas JPEG 0.8, en çok 10 kare/sn.
    const worker = new Worker(URL.createObjectURL(new Blob([`
      let c, g; onmessage = async ({ data }) => { const b = data.bitmap;
        if (!c || c.width !== b.width) { c = new OffscreenCanvas(b.width, b.height); g = c.getContext('2d'); }
        g.drawImage(b, 0, 0); b.close(); const blob = await c.convertToBlob({ type: 'image/jpeg', quality: 0.8 });
        const buf = await blob.arrayBuffer(); postMessage(buf, [buf]); };`], { type: 'text/javascript' })));
    worker.onmessage = ({ data }) => {
      // Kare, CDP üstünden .NET'e base64 metin olarak gider (Linux'ta paylaşılan arabellek yok).
      let s = ''; const u = new Uint8Array(data); for (let i = 0; i < u.length; i += 0x8000) s += String.fromCharCode.apply(null, u.subarray(i, i + 0x8000));
      window.__frame(btoa(s).length); busy = false;
    };
    let busy = false;
    setInterval(() => {
      if (busy || !video.videoWidth) return;
      busy = true;
      const scale = Math.min(1, 1280 / video.videoWidth);
      createImageBitmap(video, { resizeWidth: Math.round(video.videoWidth * scale), resizeHeight: Math.round(video.videoHeight * scale), resizeQuality: 'medium' })
        .then(bitmap => worker.postMessage({ bitmap }, [bitmap])).catch(() => { busy = false; });
    }, 100);
  });

  // Adaylar teklif/yanıttan önce kurulan dinleyiciyle toplanır: tek .local adayı hızlı sunucuda dinleyici kurulmadan biterdi.
  const exchange = async (from, to) => {
    for (const c of await from.evaluate(() => gathered)) await to.evaluate(c => pc.addIceCandidate(c), c);
  };
  const offer = await tx.evaluate(async () => { await pc.setLocalDescription(); return pc.localDescription.toJSON(); });
  const txIce = exchange(tx, rx);
  const answer = await rx.evaluate(async o => { await pc.setRemoteDescription(o); await pc.setLocalDescription(); return pc.localDescription.toJSON(); }, offer);
  const rxIce = exchange(rx, tx);
  await tx.evaluate(a => pc.setRemoteDescription(a), answer);
  await tx.evaluate(() => tune());
  await Promise.race([Promise.all([txIce, rxIce]), new Promise(r => setTimeout(r, 3000))]);

  const stats = () => rx.evaluate(async () => {
    let out = {}; (await pc.getStats()).forEach(s => { if (s.type === 'inbound-rtp' && s.kind === 'video') out = { decoded: s.framesDecoded, w: s.frameWidth, h: s.frameHeight, codec: s.codecId }; });
    return out;
  });
  await new Promise(r => setTimeout(r, 8000)); // bit hızı ve çözünürlük otursun
  const pids = descendants(browserPid(marker));
  if (process.env.COUCHSUBS_BENCH_DETAIL) for (const pid of pids) { try { const t = (fs.readFileSync(`/proc/${pid}/cmdline`, 'utf8').match(/--type=([a-z-]+)/) || [, 'browser'])[1]; const p = (fs.readFileSync(`/proc/${pid}/smaps_rollup`, 'utf8').match(/^Pss:\s+(\d+)/m) || [, 0])[1]; console.error(t, Math.round(p / 1024), 'MB'); } catch {} }
  const before = sample(pids), statsBefore = await stats(), framesBefore = frames, bytesBefore = bytes;
  const started = Date.now();
  let peakPss = before.pssMb;
  while (Date.now() - started < seconds * 1000) {
    await new Promise(r => setTimeout(r, 1000));
    peakPss = Math.max(peakPss, sample(descendants(browserPid(marker))).pssMb);
  }
  const elapsed = (Date.now() - started) / 1000;
  const after = sample(descendants(browserPid(marker))), statsAfter = await stats();
  const captured = frames - framesBefore;
  console.log(JSON.stringify({
    cpuModel: (fs.readFileSync('/proc/cpuinfo', 'utf8').match(/model name\s*:\s*(.*)/) || [])[1],
    cores: require('node:os').availableParallelism(),
    stream: `${statsAfter.w}x${statsAfter.h}`,
    decodedFps: +((statsAfter.decoded - statsBefore.decoded) / elapsed).toFixed(1),
    capturedFps: +(captured / elapsed).toFixed(1),
    jpegBase64Kb: captured ? Math.round((bytes - bytesBefore) / captured / 1024) : 0,
    receiverCpuCores: +((after.cpu - before.cpu) / ticks / elapsed).toFixed(2),
    receiverPssMb: Math.round(after.pssMb),
    receiverPeakPssMb: Math.round(peakPss),
  }, null, 1));
  await sender.close();
  await receiver.close();
})().catch(error => { console.error(error); process.exit(1); });

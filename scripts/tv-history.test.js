// SPDX-License-Identifier: AGPL-3.0-only
// "Geçmiş" altyazı modu (TV uygulaması 0.9.134; bilgisayardaki Ayarlar › Altyazı › Önceki Satırlar › Geçmiş): son satırlar
// sohbet gibi alt alta kalır, en yenisi en altta; eskiler kademeli soluk (%100 → %55); "temizle" geçmişi kaldırmaz; sessizlik
// süresi dolunca bütün yığın solup kalkar. Alanı göndermeyen eski bilgisayarda TV eskisi gibi davranır. Sayfa
// (tv-webos/index.html; Samsung ve Android TV de aynı sayfayı kullanır) gerçek Chromium'da sahte platform ve bağlantıyla
// açılır. COUCHSUBS_GECMIS_SHOTS (klasör) verilirse oyun karesi üstünde önce/sonra görüntüleri de yazılır.
// node --test scripts/tv-history.test.js — tarayıcı yolu: COUCHSUBS_TEST_BROWSER.
'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { spawnSync } = require('node:child_process');
const { pathToFileURL } = require('node:url');

const root = path.join(__dirname, '..', 'tv-webos');
const frame = path.join(__dirname, '..', 'testdata', 'frames', 'gta6-08-jason.jpg');
const browser = [process.env.COUCHSUBS_TEST_BROWSER, process.env.CHROME_BIN,
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser',
  '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'].find(p => p && fs.existsSync(p));

// Sahte platform ve bağlantı: TV'ye ya da ağa çıkılmaz. Olaylar sanal zamanda gelir (--virtual-time-budget).
const PRELUDE = `
window.COUCHSUBS_PLATFORM = {
  backKey: 461, init: function () {}, onRelaunch: function () {}, exit: function () {},
  launchParams: function () { return { server: 'http://192.0.2.1:47123' }; },
  showHdmi: function (port, host, onStatus) { onStatus('playing'); },
  findConsolePort: function (callback) { callback(1, 'PS5'); },
  localAddress: function (callback) { callback(null); }
};
window.XMLHttpRequest = function () { this.status = 0; this.responseText = ''; };
XMLHttpRequest.prototype.open = function () {};
XMLHttpRequest.prototype.send = function () {
  var xhr = this;
  setTimeout(function () {
    xhr.status = 200;
    xhr.responseText = JSON.stringify({ app: 'couchsubs', auth: 0, id: 'test' });
    if (xhr.onload) xhr.onload();
  }, 10);
};
window.EventSource = function () {
  var es = this;
  this.readyState = 1;
  this.listeners = {};
  window.__stream = this;
  setTimeout(function () { if (es.onopen) es.onopen(); }, 10);
};
EventSource.prototype.addEventListener = function (name, fn) { (this.listeners[name] = this.listeners[name] || []).push(fn); };
EventSource.prototype.close = function () { this.readyState = 2; };
window.__send = function (name, data) {
  var list = (window.__stream && window.__stream.listeners[name]) || [];
  for (var i = 0; i < list.length; i++) list[i]({ data: JSON.stringify(data) });
};
`;

const MEASURE = `
function __measure() {
  var lines = [];
  var items = document.querySelectorAll('#subtitle-history .history-line');
  for (var i = 0; i < items.length; i++) {
    lines.push({ text: items[i].firstChild.textContent, opacity: Math.round(parseFloat(getComputedStyle(items[i]).opacity) * 100) / 100,
      leaving: items[i].className.indexOf('leaving') >= 0, top: Math.round(items[i].getBoundingClientRect().top) });
  }
  var current = document.getElementById('subtitle-text');
  return { history: lines, current: current.textContent, currentTop: Math.round(current.getBoundingClientRect().top),
    hidden: document.getElementById('subtitle').className === 'hidden',
    prev: document.getElementById('subtitle-prev').className !== 'hidden' ? document.getElementById('subtitle-prev-text').textContent : null };
}
`;

const LINES = ['Jason: Tamam. Gidelim.', 'Lucia: Yakınımda kal. Bunu birlikte yapacağız.', 'Cal: Bir sürü silah sesi duyuyorum!',
  'Jason: Arabaya bin, hemen!', 'Lucia: Polis geliyor, sağdan dön.'];
const SPEAKERS = [{ name: 'Jason', color: '#5AB0FF' }, { name: 'Lucia', color: '#FFA94D' }, { name: 'Cal', color: '#8FD16A' }];

// style olayı, ardından satırlar `gap` ms arayla (eskisi gibi kısa süreli), aralarda oyundan "temizle"; ölçüm `at` ms'de.
function scene(style, count, gap, at) {
  let script = `setTimeout(function () { __send('style', ${JSON.stringify(style)}); }, 2000);\n`;
  for (let i = 0; i < count; i++) {
    script += `setTimeout(function () { __send('subtitle', { text: ${JSON.stringify(LINES[i])}, duration: 2500, speakerNames: ${JSON.stringify(SPEAKERS)} }); }, ${3000 + i * gap});\n`;
    script += `setTimeout(function () { __send('clear', {}); }, ${3000 + i * gap + 2600});\n`;
  }
  script += `setTimeout(function () { document.getElementById('__result').textContent = JSON.stringify(__measure()); }, ${at});\n`;
  return script;
}

function render(style, count, gap, at, shot) {
  const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'couchsubs-history-test-'));
  try {
    for (const file of fs.readdirSync(root)) {
      if (/\.(js|css|png)$/.test(file) && file !== 'platform.js') fs.copyFileSync(path.join(root, file), path.join(temp, file));
    }
    fs.writeFileSync(path.join(temp, 'platform.js'), PRELUDE);
    let html = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
    // Görüntü için: HDMI görüntüsü yerine oyun karesi; panel ve bekleme ekranı gizli.
    const backdrop = shot ? `<style>html, body { background: #000 url('${pathToFileURL(frame).href}') center / cover no-repeat !important; }
      body > *:not(#subtitle):not(#subtitle-cover):not(script) { visibility: hidden !important; } #__result { display: none; }</style>` : '';
    html = html.replace('<script src="app.js"></script>',
      `<script src="app.js"></script>${backdrop}<pre id="__result"></pre><script>${MEASURE}${scene(style, count, gap, at)}</script>`);
    fs.writeFileSync(path.join(temp, 'index.html'), html);
    const args = ['--headless=new', '--disable-gpu', '--disable-background-networking', '--no-first-run',
      '--no-default-browser-check', '--hide-scrollbars', '--force-device-scale-factor=1', '--window-size=1920,1080',
      '--allow-file-access-from-files',
      ...(process.platform === 'linux' ? ['--no-sandbox'] : []), '--user-data-dir=' + path.join(temp, 'profile'),
      '--virtual-time-budget=' + (at + 400)];
    if (shot) args.push('--screenshot=' + shot);
    else args.push('--dump-dom');
    const run = spawnSync(browser, [...args, pathToFileURL(path.join(temp, 'index.html')).href],
      { encoding: 'utf8', timeout: 90000, windowsHide: true });
    assert.equal(run.status, 0, String(run.error || run.stderr));
    if (shot) return null;
    const match = run.stdout.match(/<pre id="__result">([^<]+)<\/pre>/);
    assert.ok(match, 'Tarayıcı ölçüm üretmedi');
    return JSON.parse(match[1].replace(/&quot;/g, '"').replace(/&amp;/g, '&'));
  } finally {
    fs.rmSync(temp, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
  }
}

const HISTORY = { background: 90, backgroundColor: '#101014', textHex: '#FFFFFF', placement: 'fixed', bottomPercent: 7,
  stackPrevious: true, history: true, historyLines: 3, historyFade: 20, nameOnly: true };

if (process.env.CI) assert.ok(browser, 'CI: gerçek yerleşim testi için Chrome/Edge gerekli');
const skip = !browser && 'Chrome/Edge bulunamadı';

test('Geçmiş: satırlar alt alta kalır, en eski üstte ve en soluk, "temizle" kaldırmaz, en fazlası düşer', { skip }, (t) => {
  // Dört satır 4 sn arayla (her biri kendi süresinde kalkardı); en çok üç satır: ilk satır düşer.
  const r = render(HISTORY, 4, 4000, 3000 + 3 * 4000 + 1500);
  t.diagnostic(JSON.stringify(r));
  assert.equal(r.hidden, false);
  assert.equal(r.current, LINES[3]);
  const kept = r.history.filter(line => !line.leaving);
  assert.deepEqual(kept.map(line => line.text), [LINES[1], LINES[2]]);
  // 3 satırda: en eski 0,55, bir üstteki 0,78 (opaklık kutuyla birlikte; zemin koyu değil).
  assert.deepEqual(kept.map(line => line.opacity), [0.55, 0.78]);
  assert.ok(kept[0].top < kept[1].top && kept[1].top < r.currentTop, 'eskiler yukarıda, en yeni en altta');
  assert.equal(r.prev, null, 'hızlı konuşma satırları kullanılmaz');
});

test('Geçmiş: sessizlik süresi dolunca bütün yığın kalkar', { skip }, (t) => {
  const r = render(Object.assign({}, HISTORY, { historyFade: 5 }), 2, 2000, 3000 + 2000 + 5000 + 1300);
  t.diagnostic(JSON.stringify(r));
  assert.equal(r.hidden, true);
  assert.equal(r.history.length, 0);
});

test('Geçmiş, "Hiç solmasın": satırlar uzun sessizlikte de kalır', { skip }, (t) => {
  const r = render(Object.assign({}, HISTORY, { historyFade: 0 }), 2, 2000, 3000 + 2000 + 40000);
  t.diagnostic(JSON.stringify(r));
  assert.equal(r.hidden, false);
  assert.equal(r.current, LINES[1]);
  assert.deepEqual(r.history.map(line => line.text), [LINES[0]]);
});

test('Alanı göndermeyen eski bilgisayar: geçmiş yok, satır kendi süresinde kalkar (eski davranış)', { skip }, (t) => {
  const old = Object.assign({}, HISTORY);
  delete old.history; delete old.historyLines; delete old.historyFade;
  const r = render(old, 2, 4000, 3000 + 4000 + 1000);
  t.diagnostic(JSON.stringify(r));
  assert.equal(r.history.length, 0);
  assert.equal(r.current, LINES[1]);
  const gone = render(old, 2, 4000, 3000 + 4000 + 4000);
  assert.equal(gone.hidden, true);
});

// Önce/sonra görüntüleri (Sinan Bey'in onayı için): oyun karesi üstünde hızlı konuşma (önce) ve Geçmiş, beş satır (sonra).
const shots = process.env.COUCHSUBS_GECMIS_SHOTS;
test('Önce/sonra görüntüleri', { skip: (!browser && 'Chrome/Edge bulunamadı') || (!shots && 'COUCHSUBS_GECMIS_SHOTS verilmedi') }, () => {
  const style = Object.assign({}, HISTORY, { historyLines: 5, background: 85 });
  fs.mkdirSync(path.join(shots, 'once'), { recursive: true });
  fs.mkdirSync(path.join(shots, 'sonra'), { recursive: true });
  const fast = Object.assign({}, style, { history: false });
  render(fast, 5, 500, 3000 + 4 * 500 + 300, path.join(shots, 'once', 'tv-hizli.png'));
  render(style, 5, 3000, 3000 + 4 * 3000 + 800, path.join(shots, 'sonra', 'tv-gecmis.png'));
});

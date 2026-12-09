// SPDX-License-Identifier: AGPL-3.0-only
// Linux sunucusu: Xbox köprüsünden (bridge.cjs) önce NODE_OPTIONS=--require ile yüklenir. Köprü Xbox hizmetine ekran
// boyutunu X-MS-Device-Info başlığında 1920x1080 diye bildirir; burada COUCHSUBS_XBOX_WIDTH/HEIGHT yazılır (varsayılan
// 1280x720: OCR yalnız altyazı şeridini okur, GPU'suz sunucuda H.264 çözme yükü yarıya iner). bridge.cjs değişmez.
// stdout köprünün makine kanalıdır: bu dosya hiçbir şey yazmaz.
'use strict';
const width = Number(process.env.COUCHSUBS_XBOX_WIDTH) || 0;
const height = Number(process.env.COUCHSUBS_XBOX_HEIGHT) || 0;

function patchHeaders(headers) {
  if (!headers || typeof headers !== 'object' || headers instanceof Headers || Array.isArray(headers)) return headers;
  const key = Object.keys(headers).find(name => name.toLowerCase() === 'x-ms-device-info');
  if (!key) return headers;
  try {
    const info = JSON.parse(headers[key]);
    const dimensions = info?.dev?.displayInfo?.dimensions;
    if (!dimensions) return headers;
    dimensions.widthInPixels = width;
    dimensions.heightInPixels = height;
    return { ...headers, [key]: JSON.stringify(info) };
  } catch {
    return headers;
  }
}

if (width > 0 && height > 0 && typeof globalThis.fetch === 'function') {
  const original = globalThis.fetch;
  globalThis.fetch = (input, init) => original(input, init && init.headers ? { ...init, headers: patchHeaders(init.headers) } : init);
}

module.exports = { patchHeaders };

// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using CouchSubs.Linux.Xbox;
using CouchSubs.Shell;

namespace CouchSubs.Linux.Xbox
{
    /// <summary>
    /// Linux'ta Xbox: Windows'la ortak <c>XboxService</c> + <c>XboxBridge</c> (windows/src/CouchSubs.App/Services/XboxBridge.cs,
    /// derlemeye bağlantıyla girer, kopyalanmaz) bridge.cjs'i Node ile çalıştırır. Oynatıcı başsız Chromium'dadır.
    /// </summary>
    public static class LinuxXbox
    {
        public static XboxOptions Options { get; private set; } = XboxOptions.Default;

        /// <summary>Oturumların oynatıcıyı açtığı yer (testlerde değiştirilir).</summary>
        public static XboxPlayerFactory PlayerFactory { get; set; } = PlaywrightXboxPlayer.Factory(XboxOptions.Default);

        /// <summary>Köprü ve oynatıcı dosyaları imajda var mı (yoksa panelde Xbox görünmez).</summary>
        public static bool Available =>
            File.Exists(Path.Combine(PlaywrightXboxPlayer.Folder, "bridge.cjs")) && File.Exists(Path.Combine(PlaywrightXboxPlayer.Folder, "player.html"));

        /// <summary>
        /// Ortam değişkenlerini okur ve köprünün çözünürlük ön yüklemesini (xbox-resolution.cjs) kurar: köprü Xbox'a
        /// ekran boyutunu <c>X-MS-Device-Info</c> başlığında 1920×1080 diye bildirir; Linux'ta varsayılan 1280×720 istenir.
        /// bridge.cjs değişmez: ön yükleme <c>NODE_OPTIONS=--require</c> ile köprüden önce yüklenip <c>fetch</c>'teki başlığı
        /// değiştirir. Köprü Node'u bu süreçten başlattığı için ortamı devralır.
        /// </summary>
        public static void Configure()
        {
            Options = XboxOptions.FromEnvironment();
            PlayerFactory = PlaywrightXboxPlayer.Factory(Options);
            var preload = Path.Combine(PlaywrightXboxPlayer.Folder, "xbox-resolution.cjs");
            if (!File.Exists(preload)) return;
            Environment.SetEnvironmentVariable("COUCHSUBS_XBOX_WIDTH", Options.StreamWidth.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable("COUCHSUBS_XBOX_HEIGHT", Options.StreamHeight.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var existing = Environment.GetEnvironmentVariable("NODE_OPTIONS");
            Environment.SetEnvironmentVariable("NODE_OPTIONS", $"{existing} --require \"{preload}\"".Trim());
        }
    }
}

namespace CouchSubs.App.Services
{
    /// <summary>
    /// Ortak XboxService'in (XboxBridge.cs) açtığı oturum. Windows'ta aynı adlı sınıf WebView2 kullanır; Linux'ta bu ad
    /// <see cref="LinuxXboxStreamSession"/>'a çıkar. <paramref name="playAudio"/> yok sayılır: ses kipi
    /// <c>COUCHSUBS_XBOX_AUDIO</c>'dadır (sunucunun hoparlörü olmayabilir).
    /// </summary>
    internal sealed class XboxStreamSession(XboxBridge bridge, XboxConsole console, string token, Action<string> tokenUpdated,
                                            bool legacyFrameRate, bool playAudio)
        : LinuxXboxStreamSession(new BridgeCalls(bridge), console, token, tokenUpdated, LinuxXbox.PlayerFactory, LinuxXbox.Options, legacyFrameRate)
    {
        /// <summary>Paneldeki ses ayarı; çalınıp çalınmayacağına <see cref="XboxOptions.PlayAudio"/> karar verir.</summary>
        internal bool RequestedAudio { get; } = playAudio;

        private sealed class BridgeCalls(XboxBridge bridge) : IXboxBridgeCalls
        {
            public Task RestoreAsync(string token) => bridge.RestoreAsync(token);
            public Task<JsonElement> CallAsync(string command, object? args = null) => bridge.CallAsync(command, args);
        }
    }
}

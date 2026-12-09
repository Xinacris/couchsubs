// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using Microsoft.Playwright;

namespace CouchSubs.Linux.Xbox;

/// <summary>
/// Xbox oynatıcı sayfasını (<c>xbox-bridge/player.html</c>) çalıştıran yer. Windows'ta WebView2, Linux'ta başsız Chromium;
/// testlerde sahtesi. Sayfa ile iletişim WebView2'deki gibi JSON iletileridir.
/// </summary>
public interface IXboxPlayer : IAsyncDisposable
{
    /// <summary>Sayfadan gelen ileti (<c>window.chrome.webview.postMessage</c>). Herhangi bir iş parçacığında çağrılır.</summary>
    event Action<JsonElement>? Message;

    /// <summary>Sayfa ya da tarayıcı kapandı, çöktü.</summary>
    Task Closed { get; }

    /// <summary>Sayfaya ileti (WebView2'deki PostWebMessageAsJson). Sayfa kapandıysa sessizce düşer.</summary>
    Task PostAsync(string json);
}

/// <summary>Bir bağlantı için oynatıcı açar (sayfa yüklenmiş, "start" bekliyor).</summary>
public delegate Task<IXboxPlayer> XboxPlayerFactory(CancellationToken cancellationToken);

/// <summary>
/// player.html'i Playwright ile başsız Chromium'da açar. Sayfa değiştirilmez: başlangıç betiği WebView2'nin
/// <c>window.chrome.webview</c> arayüzünü taklit eder, <c>https://couchsubs-xbox.local/</c> oynatıcı klasöründen sunulur ve
/// başka her HTTP isteği engellenir. Paylaşılan arabellek (CoreWebView2SharedBuffer) yoktur: sayfa kareleri base64
/// gönderir (player.html'deki eski yol).
/// </summary>
public sealed class PlaywrightXboxPlayer : IXboxPlayer
{
    public const string Host = "couchsubs-xbox.local";

    /// <summary>
    /// WebView2 taklidi ve dış STUN'un kapatılması. Xbox ev ağında host adaylarıyla bağlanır; RTCPeerConnection'a verilen
    /// ICE sunucuları boşaltılır ki tarayıcı ağ dışına (STUN) çıkmasın.
    /// </summary>
    internal const string Shim = """
        (() => {
          const target = new EventTarget();
          window.chrome = window.chrome || {};
          window.chrome.webview = {
            postMessage: message => window.__couchsubsPost(JSON.stringify(message)),
            addEventListener: (type, listener) => target.addEventListener(type, listener),
            removeEventListener: (type, listener) => target.removeEventListener(type, listener),
          };
          window.__couchsubsDeliver = text => target.dispatchEvent(new MessageEvent('message', { data: JSON.parse(text) }));
          const Native = window.RTCPeerConnection;
          if (Native) {
            const Patched = function (config, ...rest) { return new Native({ ...(config || {}), iceServers: [] }, ...rest); };
            Patched.prototype = Native.prototype;
            Object.setPrototypeOf(Patched, Native);
            window.RTCPeerConnection = Patched;
          }
        })();
        """;

    private readonly IPlaywright playwright;
    private readonly IBrowser browser;
    private readonly IPage page;
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int disposed;

    public event Action<JsonElement>? Message;
    public Task Closed => closed.Task;

    private PlaywrightXboxPlayer(IPlaywright playwright, IBrowser browser, IPage page)
    {
        this.playwright = playwright;
        this.browser = browser;
        this.page = page;
        browser.Disconnected += (_, _) => closed.TrySetResult();
        page.Crash += (_, _) => closed.TrySetResult();
        page.Close += (_, _) => closed.TrySetResult();
    }

    /// <summary>Oynatıcının klasörü (bridge.cjs ve player.html; Windows'taki gibi uygulamanın yanında).</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "xbox-bridge");

    public static XboxPlayerFactory Factory(XboxOptions options) => cancellationToken => OpenAsync(options, cancellationToken);

    public static async Task<IXboxPlayer> OpenAsync(XboxOptions options, CancellationToken cancellationToken)
    {
        var folder = Folder;
        if (!File.Exists(Path.Combine(folder, "player.html")))
            throw new FileNotFoundException(CouchSubs.Core.Localizer.Current["The Xbox player is missing."]);
        var playwright = await Playwright.CreateAsync();
        IBrowser? browser = null;
        try
        {
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                Args =
                [
                    "--autoplay-policy=no-user-gesture-required",
                    "--disable-background-timer-throttling",
                    "--disable-renderer-backgrounding",
                    "--disable-backgrounding-occluded-windows",
                    // Ses yalnız ALSA kipinde çalınır; başka kiplerde tarayıcı hiç ses aygıtı açmaz.
                    .. options.PlayAudio ? Array.Empty<string>() : ["--mute-audio"],
                ],
            });
            cancellationToken.ThrowIfCancellationRequested();
            var context = await browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 720 } });
            await context.RouteAsync("**/*", route => Serve(route, folder));
            await context.AddInitScriptAsync(Shim);
            var page = await context.NewPageAsync();
            var player = new PlaywrightXboxPlayer(playwright, browser, page);
            await page.ExposeFunctionAsync("__couchsubsPost", (string json) => player.Receive(json));
            var response = await page.GotoAsync($"https://{Host}/player.html");
            if (response is null || !response.Ok) throw new IOException("Xbox oynatıcı sayfası açılamadı");
            return player;
        }
        catch
        {
            if (browser is not null) await browser.CloseAsync();
            playwright.Dispose();
            throw;
        }
    }

    /// <summary>Oynatıcı klasöründeki dosyalar sunulur; klasör dışına çıkan yol ve başka adresler engellenir.</summary>
    private static Task Serve(IRoute route, string folder)
    {
        if (!Uri.TryCreate(route.Request.Url, UriKind.Absolute, out var url) || url.Host != Host) return route.AbortAsync("blockedbyclient");
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(folder, Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/'))));
        if (!file.StartsWith(root, StringComparison.Ordinal) || !File.Exists(file)) return route.FulfillAsync(new RouteFulfillOptions { Status = 404 });
        return route.FulfillAsync(new RouteFulfillOptions { Path = file });
    }

    private void Receive(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            Message?.Invoke(document.RootElement.Clone());
        }
        catch (JsonException) { /* Bozuk ileti yok sayılır. */ }
    }

    public async Task PostAsync(string json)
    {
        if (Volatile.Read(ref disposed) != 0 || closed.Task.IsCompleted) return;
        try { await page.EvaluateAsync("text => window.__couchsubsDeliver(text)", json); }
        catch (PlaywrightException) { /* Sayfa bu arada kapandı. */ }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try { await browser.CloseAsync(); }
        catch (PlaywrightException) { /* Tarayıcı zaten kapanmış. */ }
        playwright.Dispose();
        closed.TrySetResult();
    }
}

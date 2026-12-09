// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using CouchSubs.Core;
using CouchSubs.RemotePlay;
using CouchSubs.Shell;

namespace CouchSubs.Linux.Xbox;

/// <summary>Xbox köprüsüne (bridge.cjs) çağrı; gerçekte Windows'la ortak XboxBridge, testlerde sahtesi.</summary>
public interface IXboxBridgeCalls
{
    Task RestoreAsync(string token);
    Task<JsonElement> CallAsync(string command, object? args = null);
}

/// <summary>
/// Xbox ev yayını oturumu, Linux'ta. Windows'taki <c>XboxStreamSession</c>'ın (CouchSubs.App) akışını izler; oradaki WPF
/// parçaları (DispatcherTimer, WebView2, JpegBitmapDecoder) yerine zamanlayıcı görevleri, <see cref="IXboxPlayer"/> ve
/// <see cref="JpegFrames"/> kullanılır. Bütün kararlar Windows ile ortak Shell sınıflarındadır: yeniden deneme
/// (<see cref="XboxRetryPlan"/>), ilk kare (<see cref="XboxFirstFrameWatch"/>), görüntü bekçisi
/// (<see cref="XboxPictureWatch"/>), canlı tutma (<see cref="XboxKeepalive"/>), metinler (<see cref="XboxStop"/>,
/// <see cref="XboxEndCauses"/>).
/// <para>Yaşam döngüsü Windows'la aynı: önceki oturumun kapanışı beklenir; köprü "start"tan önce kapatılamamış eski oturumu
/// kapatır; görüntü düşünce oturum yeniden kurulur; durdurulunca oynatıcıya "stop" gider, tarayıcı kapanır, oturum Xbox
/// hizmetinde kapatılır (DELETE).</para>
/// Durum değişkenleri <c>gate</c> kilidiyle korunur (Windows'ta arayüz iş parçacığı).
/// </summary>
public class LinuxXboxStreamSession : IStreamSession
{
    /// <summary>Oynatıcı sayfası yalnız WebRTC el sıkışma komutlarını çağırabilir; giriş ve jeton dönen komutlar ona kapalı.</summary>
    private static readonly HashSet<string> PlayerCommands = ["sdp", "chatSdp", "ice"];

    /// <summary>Oynatıcının WebRTC bağlantısını kapatması için tanınan süre (Windows'taki PlayerCloseGraceMs).</summary>
    internal static int PlayerCloseGraceMs = 300;

    /// <summary>Son açılan oturumun döngüsü: yeni oturum eskisinin kapanışını bekler (köprü tektir).</summary>
    private static Task lastRun = Task.CompletedTask;
    private static readonly object RunGate = new();

    private readonly IXboxBridgeCalls bridge;
    private readonly XboxConsole console;
    private readonly Action<string> tokenUpdated;
    private readonly XboxPlayerFactory openPlayer;
    private readonly Func<byte[], string, Frame?> decode;
    private readonly XboxOptions options;
    private readonly bool legacyFrameRate;
    private readonly Action<string> log;
    private readonly CancellationTokenSource cancel = new();
    private readonly object gate = new();
    private readonly XboxRetryPlan retries = new();
    private readonly LinuxCpuLoad cpu = new();

    private string currentToken;
    private bool started;
    private bool gaveUp;
    private FrameCadence cadence = new();

    // --- Bir bağlantının durumu (oynatıcı açıkken) ---
    private IXboxPlayer? player;
    private TaskCompletionSource<bool>? playerEnded;
    private CancellationTokenSource? connectionTimers;
    private volatile bool playerStopping;
    private int frameBusy;
    private XboxFirstFrameWatch? watch;
    private XboxPictureWatch? pictureWatch;
    private long pictureCallbacks;
    private long connectedAt;
    private bool keyframeReady;
    private bool lastAudioOnly;
    private string? negotiatedCodec;
    private long connectionFrames;
    private long firstFrameAt;
    private long streamingSince;
    private volatile string streamSize = "?";
    private string? endReason;
    private XboxEndCause? endCause;

    public LinuxXboxStreamSession(IXboxBridgeCalls bridge, XboxConsole console, string token, Action<string> tokenUpdated,
                                  XboxPlayerFactory openPlayer, XboxOptions options, bool legacyFrameRate,
                                  Func<byte[], string, Frame?>? decode = null, Action<string>? log = null)
    {
        this.bridge = bridge;
        this.console = console;
        currentToken = token;
        this.tokenUpdated = tokenUpdated;
        this.openPlayer = openPlayer;
        this.options = options;
        this.legacyFrameRate = legacyFrameRate;
        this.decode = decode ?? JpegFrames.Decode;
        this.log = log ?? (line => RemotePlayLog.Note("[Xbox] " + line));
    }

    public event Action<Frame>? FrameReceived;
    public event Action<SessionState>? StateChanged;
    public event Action<RegisteredConsole>? ConsoleMoved { add { } remove { } }

    public bool HasGivenUp => Volatile.Read(ref gaveUp);

    /// <summary>Bu oturumun döngüsü (testler bekler).</summary>
    internal Task Run { get; private set; } = Task.CompletedTask;

    public void UseCadence(FrameCadence value) => cadence = value;

    private void Log(string line) => log(line);

    public void Start()
    {
        lock (gate)
        {
            if (started) return;
            started = true;
        }
        lock (RunGate)
        {
            var previous = lastRun;
            Run = lastRun = Task.Run(() => RunAfterAsync(previous));
        }
    }

    private async Task RunAfterAsync(Task previous)
    {
        if (!previous.IsCompleted)
        {
            var waiting = System.Diagnostics.Stopwatch.StartNew();
            var timedOut = false;
            try { await previous.WaitAsync(XboxCloseWait.WaitLimit); }
            catch (TimeoutException) { timedOut = true; }
            catch { /* Eski oturumun hatası yenisini durdurmaz. */ }
            Log(XboxCloseWait.Line(1, waiting.Elapsed, timedOut));
        }
        if (cancel.IsCancellationRequested) return;
        try { await RunAsync(); }
        catch (Exception error) { Log($"beklenmeyen hata: {error.GetType().Name}: {error.Message}"); }
    }

    private static string Mask(string? value) => string.IsNullOrEmpty(value) ? "?" : value.Length <= 8 ? value : value[..8] + "…";

    private static string? ErrorDetails(JsonElement status)
    {
        if (status.ValueKind != JsonValueKind.Object || !status.TryGetProperty("errorDetails", out var details)) return null;
        return details.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(details.GetString()) ? null : details.GetString(),
            JsonValueKind.Object when details.EnumerateObject().Any(p => p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
                && !(p.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(p.Value.GetString()))) => details.GetRawText(),
            _ => null,
        };
    }

    private async Task RunAsync()
    {
        Log($"konsol: id {console.Id}, ad {console.Name}, model {console.Model}; ses: {options.Audio.ToString().ToLowerInvariant()}, " +
            $"istenen çözünürlük {options.StreamWidth}x{options.StreamHeight}");
        while (!cancel.IsCancellationRequested)
        {
            string? reason = null;
            var cause = XboxEndCause.Network;
            var permanent = false;
            var noFirstFrame = false;
            TaskCompletionSource<bool>? ended = null;
            try
            {
                StateChanged?.Invoke(SessionState.Connecting);
                await bridge.RestoreAsync(currentToken);
                var startedSession = await bridge.CallAsync("start", new { consoleId = console.Id });
                RememberToken(startedSession);
                Log($"play yanıtı: oturum {Mask(startedSession.TryGetProperty("sessionId", out var sid) ? sid.GetString() : null)}");
                if (startedSession.TryGetProperty("closedStale", out var stale) && stale.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    Log(stale.GetBoolean() ? "önceki oturum Xbox'ta açık kalmıştı: yeni oturumdan önce kapatıldı"
                        : "önceki oturum Xbox'ta açık kalmış olabilir ve kapatılamadı; bir sonraki denemede yeniden kapatılacak");
                string? lastState = null;
                for (var attempt = 0; attempt < 90 && !cancel.IsCancellationRequested; attempt++)
                {
                    var status = await bridge.CallAsync("status");
                    RememberToken(status);
                    var state = status.ValueKind == JsonValueKind.Object && status.TryGetProperty("state", out var value) ? value.GetString() : null;
                    if (state != lastState) Log($"state: {lastState ?? "-"} → {state ?? "?"}");
                    lastState = state;
                    if (status.ValueKind == JsonValueKind.Object && status.TryGetProperty("connected", out _)) Log("connect: başarılı");
                    var details = ErrorDetails(status);
                    if (details is not null) Log($"errorDetails: {details}");
                    if (state == "Provisioned") break;
                    if (state == "Failed" || details is not null)
                    {
                        permanent = true;
                        throw new InvalidOperationException(details ?? Localizer.Current["Couldn't start the Xbox stream"]);
                    }
                    if (attempt == 89) throw new TimeoutException(Localizer.Current["Timed out waiting for the Xbox stream to be ready."]);
                    await Task.Delay(1000, cancel.Token);
                }
                if (cancel.IsCancellationRequested) break;
                ended = await OpenPlayerAsync();
                await ended.Task.WaitAsync(cancel.Token);
                if (!cancel.IsCancellationRequested) throw new IOException(endReason ?? Localizer.Current["The Xbox picture connection closed."]);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception error)
            {
                lock (gate)
                {
                    reason = error.Message;
                    cause = endCause ?? CauseOf(error);
                }
                Log($"kopma: {reason}");
            }
            finally
            {
                if (ended is not null)
                {
                    var first = Interlocked.Exchange(ref firstFrameAt, 0);
                    noFirstFrame = Interlocked.Read(ref connectedAt) != 0 && first == 0 && !cancel.IsCancellationRequested;
                    if (noFirstFrame) cause = XboxEndCause.Timeout;
                    Log(XboxStop.Summary(cancel.IsCancellationRequested ? null : reason ?? endReason, Interlocked.Exchange(ref connectionFrames, 0),
                        first == 0 ? null : TimeSpan.FromMilliseconds(Environment.TickCount64 - first), cancel.IsCancellationRequested ? null : cause));
                }
                if (player is not null)
                {
                    // Oynatıcı WebRTC bağlantısını ve veri kanallarını kendisi kapatsın (Xbox kapanışı hemen görür).
                    await PostPlayerStopAsync();
                    await Task.Delay(PlayerCloseGraceMs);
                }
                await ClosePlayerAsync();
                await StopRemoteAsync();
            }
            if (cancel.IsCancellationRequested) break;
            Log(XboxEndCauses.Line(cause, reason));
            var since = Interlocked.Exchange(ref streamingSince, 0);
            lock (gate)
            {
                endReason = null;
                endCause = null;
            }
            var delay = retries.Failed(permanent, noFirstFrame, since == 0 ? null : Environment.TickCount64 - since, reason);
            if (noFirstFrame && XboxStop.IsAudioOnly(reason))
                Log(XboxStop.AudioOnlyLine);
            else if (noFirstFrame)
                Log($"Xbox görüntü göndermedi: bağlantı kuruldu ama tek kare gelmedi ({retries.Failures}. bağlantı; neden: {XboxStop.Shorten(reason)}). " +
                    "Xbox'ta Ayarlar › Cihazlar ve bağlantılar › Uzak özellikler açık mı, Xbox kablolu mu? Tanı satırlarında video bayt 0 ise Xbox hiç görüntü kodlamıyor");
            if (delay is null)
            {
                var limited = retries.DropLimitReached;
                Log(limited ? XboxEndCauses.LimitLine
                    : permanent ? "kalıcı hata: yeniden denenmiyor, yayın durdu"
                    : noFirstFrame ? $"{XboxRetryPlan.MaxNoPictureAttempts} bağlantıda da görüntü gelmedi: yeniden denenmiyor, yayın durdu"
                    : "yeniden bağlanma denendi: yeniden denenmiyor, yayın durdu");
                Volatile.Write(ref gaveUp, true);
                StateChanged?.Invoke(SessionState.Disconnected(DisconnectKind.Refused, XboxStop.Message(Localizer.Current, reason, noFirstFrame, limited)));
                break;
            }
            Log(XboxEndCauses.RetryLine(retries.Failures, retries.MaxRetries, delay.Value));
            StateChanged?.Invoke(SessionState.Disconnected(DisconnectKind.Other,
                Localizer.Current[noFirstFrame ? XboxStop.NoPictureRetrying : XboxEndCauses.RetryMessage(cause)]));
            try { await Task.Delay(delay.Value, cancel.Token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static XboxEndCause CauseOf(Exception error) => error switch
    {
        TimeoutException => XboxEndCause.Timeout,
        InvalidOperationException => XboxEndCause.Server,
        _ => XboxEndCauses.FromMessage(error.Message),
    };

    /// <summary>Bağlantıyı bitiren ilk olay kaydedilir; eski bağlantıdan gelen geç olay yeni bağlantının nedenini yazmaz.</summary>
    private void End(string reason, XboxEndCause cause, TaskCompletionSource<bool>? ended = null)
    {
        lock (gate)
        {
            var target = ended ?? playerEnded;
            if (target is null || target != playerEnded || target.Task.IsCompleted) return;
            endReason ??= reason;
            endCause ??= cause;
            target.TrySetResult(true);
        }
    }

    private async Task StopRemoteAsync()
    {
        try
        {
            var result = await bridge.CallAsync("stop");
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("closed", out _)) Log("oturum kapatıldı");
        }
        catch (Exception error)
        {
            Log($"oturum kapatılamadı: {XboxStop.Shorten(error.Message)}; yeni oturumdan önce yeniden denenecek");
        }
    }

    private async Task<TaskCompletionSource<bool>> OpenPlayerAsync()
    {
        var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timers = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        lock (gate)
        {
            playerEnded = ended;
            connectionTimers = timers;
            playerStopping = false;
        }
        var opened = await openPlayer(cancel.Token);
        lock (gate) player = opened;
        opened.Message += message => OnMessage(opened, message);
        _ = opened.Closed.ContinueWith(_ => End(Localizer.Current["The Xbox picture connection closed."], XboxEndCause.Network, ended),
            TaskScheduler.Default);
        await opened.PostAsync(JsonSerializer.Serialize(new { kind = "start", legacyFrameRate, playAudio = options.PlayAudio }));
        return ended;
    }

    private async Task PostPlayerStopAsync()
    {
        var current = player;
        if (current is null) return;
        playerStopping = true;
        await current.PostAsync("{\"kind\":\"stop\"}");
    }

    private async Task ClosePlayerAsync()
    {
        IXboxPlayer? closing;
        lock (gate)
        {
            connectionTimers?.Cancel();
            connectionTimers?.Dispose();
            connectionTimers = null;
            Interlocked.Exchange(ref connectedAt, 0);
            watch = null;
            pictureWatch = null;
            pictureCallbacks = 0;
            keyframeReady = false;
            playerEnded?.TrySetResult(true);
            playerEnded = null;
            closing = player;
            player = null;
        }
        if (closing is not null)
        {
            try { await closing.DisposeAsync(); }
            catch (Exception error) { Log($"oynatıcı kapatılamadı: {XboxStop.Shorten(error.Message)}"); }
        }
    }

    // --- Oynatıcı iletileri (Windows'taki OnMessage ile aynı) ---

    private void OnMessage(IXboxPlayer from, JsonElement message)
    {
        try
        {
            if (!ReferenceEquals(from, player)) return;
            switch (message.GetProperty("kind").GetString())
            {
                case "frame":
                    if (Interlocked.Exchange(ref frameBusy, 1) != 0) return;
                    OfferFrame(from, JpegFrames.FromDataUrl(message.TryGetProperty("image", out var image) ? image.GetString() : null));
                    break;
                case "frameBinary":
                    // Paylaşılan arabellek Linux'ta yok; bu ileti gelmemeli. Gelirse oynatıcı beklemesin.
                    _ = from.PostAsync($"{{\"kind\":\"frameDone\",\"nextMs\":{cadence.IntervalMs}}}");
                    break;
                case "pipe":
                    Log(XboxPlayerPipe.Describe(message));
                    break;
                case "ice":
                    var ice = message.GetProperty("state").GetString();
                    Log($"ICE: {ice}");
                    lock (gate) pictureWatch?.IceChanged(XboxPictureWatch.IceFrom(ice), Environment.TickCount64);
                    break;
                case "peer":
                    var peer = message.GetProperty("state").GetString();
                    Log($"bağlantı: {peer}");
                    if (peer == "failed") End("Xbox WebRTC bağlantısı kesildi (ICE failed)", XboxEndCause.Network);
                    else if (peer == "closed" && !playerStopping) End("Xbox WebRTC bağlantısını kapattı", XboxEndCause.Server);
                    break;
                case "negotiated":
                    StartConnectWatch();
                    break;
                case "state":
                    OnPlayerState(message);
                    break;
                case "keyframeReady":
                    lock (gate) keyframeReady = true;
                    break;
                case "input":
                    var head = message.TryGetProperty("bytes", out var bytesValue) && bytesValue.ValueKind == JsonValueKind.Array
                        ? bytesValue.EnumerateArray().Where(b => b.ValueKind == JsonValueKind.Number).Select(b => (byte)b.GetInt32()).ToArray()
                        : [];
                    var inputLength = message.TryGetProperty("length", out var lengthValue) && lengthValue.ValueKind == JsonValueKind.Number
                        ? lengthValue.GetInt32() : head.Length;
                    if (XboxInputMessage.Describe(head, inputLength) is { } inputLine) Log("kanal input: " + inputLine);
                    break;
                case "log":
                    Log("oynatıcı: " + XboxStop.Shorten(message.TryGetProperty("text", out var logText) ? logText.GetString() : null, 300));
                    break;
                case "firstFrame":
                    OnFirstFrame(message.GetProperty("width").GetInt32(), message.GetProperty("height").GetInt32());
                    break;
                case "picture":
                    var callbacks = message.GetProperty("callbacks").GetInt64();
                    lock (gate)
                    {
                        if (callbacks > pictureCallbacks) pictureWatch?.FrameArrived(Environment.TickCount64);
                        pictureCallbacks = callbacks;
                    }
                    break;
                case "stats":
                    OnStats(message);
                    break;
                case "rpc":
                    _ = AnswerAsync(from, message.GetProperty("id").GetInt32(), message.GetProperty("command").GetString()!,
                        message.TryGetProperty("args", out var parameters) ? parameters.Clone() : (JsonElement?)null);
                    break;
            }
        }
        catch (Exception error)
        {
            Log($"oynatıcı iletisi işlenemedi: {error.Message}");
            StateChanged?.Invoke(SessionState.Disconnected(DisconnectKind.Other, error.Message));
            End(error.Message, XboxEndCause.Network);
        }
    }

    private void OnPlayerState(JsonElement message)
    {
        var state = message.GetProperty("state").GetString();
        if (state == "connected" && Interlocked.Read(ref connectedAt) != 0)
        {
            Log("WebRTC yeniden bağlandı");
        }
        else if (state == "connected")
        {
            Log("WebRTC bağlandı; ilk kare bekleniyor");
            StartFirstFrameWatch();
            StartKeepalive();
        }
        else if (state == "disconnected")
        {
            Log("WebRTC disconnected: bağlantı takıldı, toparlanması bekleniyor");
        }
        else if (state == "closed" && playerStopping)
        {
            Log("WebRTC kapatıldı (oturum kapatılıyor)");
        }
        else if (state == "closed")
        {
            Log("WebRTC closed: Xbox görüntü kanalını kapattı");
            End("Xbox görüntü kanalını kapattı", XboxEndCause.Server);
        }
        else if (state is "failed" or "error")
        {
            var detail = message.TryGetProperty("detail", out var value) ? value.GetString() : Localizer.Current["The Xbox WebRTC connection was lost"];
            Log($"WebRTC {state}: {detail}");
            End(detail ?? state, XboxEndCauses.FromMessage(detail));
        }
    }

    private void OnFirstFrame(int width, int height)
    {
        XboxFirstFrameWatch? seen;
        lock (gate)
        {
            if (playerEnded is null || playerEnded.Task.IsCompleted || cancel.IsCancellationRequested || !XboxFirstFrameWatch.IsRealFrame(width, height))
            {
                Log($"oynatıcı: kapanırken gelen {width}x{height} kare ilk kare sayılmadı");
                return;
            }
            seen = watch;
        }
        streamSize = $"{width}×{height}";
        if (Interlocked.CompareExchange(ref firstFrameAt, Environment.TickCount64, 0) == 0)
        {
            Interlocked.CompareExchange(ref streamingSince, Environment.TickCount64, 0);
            retries.PictureArrived();
            StateChanged?.Invoke(SessionState.Streaming);
        }
        if (seen is { FrameSeen: false })
        {
            seen.FrameArrived();
            Log(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"ilk kare {width}x{height}, bağlantıdan {(Environment.TickCount64 - Interlocked.Read(ref connectedAt)) / 1000.0:0.0} sn sonra, keyframe isteği {seen.KeyframesRequested}"));
        }
        StartPictureWatch();
    }

    private void OnStats(JsonElement message)
    {
        var since = Interlocked.Read(ref connectedAt);
        if (since == 0) return;
        XboxFirstFrameWatch? current;
        lock (gate)
        {
            current = watch;
            if (current is { FrameSeen: false }) lastAudioOnly = XboxStreamStats.AudioOnly(message.GetProperty("stats"));
        }
        var video = message.GetProperty("video");
        var picture = XboxStreamStats.Picture(video.GetProperty("readyState").GetInt32(), video.GetProperty("width").GetInt32(),
            video.GetProperty("height").GetInt32(), video.TryGetProperty("visibility", out var visibility) ? visibility.GetString() : null,
            video.GetProperty("callbacks").GetInt64());
        Log(XboxStreamStats.Describe(TimeSpan.FromMilliseconds(Environment.TickCount64 - since),
            current?.FrameSeen ?? Interlocked.Read(ref firstFrameAt) != 0, current?.KeyframesRequested ?? 0, message.GetProperty("stats"), picture,
            negotiatedCodec));
    }

    /// <summary>Oynatıcının el sıkışma isteği köprüye iletilir; "strip" kipinde SDP teklifinin ses bölümü kapatılır.</summary>
    private async Task AnswerAsync(IXboxPlayer from, int id, string command, JsonElement? args)
    {
        if (!PlayerCommands.Contains(command))
        {
            await from.PostAsync(JsonSerializer.Serialize(new { kind = "reply", id, error = Localizer.Current["This command isn't allowed."] }));
            return;
        }
        object? sent = args;
        if (command == "sdp" && options.Audio == XboxAudioMode.Strip && args is { ValueKind: JsonValueKind.Object } request
            && request.TryGetProperty("sdp", out var offerValue) && offerValue.GetString() is { } offer)
        {
            sent = new { sdp = XboxSdpAudio.Silence(offer) };
            Log("ses kipi strip: SDP teklifinde ses bölümü inactive yapıldı");
        }
        try
        {
            var result = await bridge.CallAsync(command, sent);
            if (command == "sdp") LogSdp(args, result);
            await from.PostAsync(JsonSerializer.Serialize(new { kind = "reply", id, value = result }));
        }
        catch (Exception error)
        {
            await from.PostAsync(JsonSerializer.Serialize(new { kind = "reply", id, error = error.Message }));
        }
    }

    private void LogSdp(JsonElement? args, JsonElement result)
    {
        var offer = args is { ValueKind: JsonValueKind.Object } request && request.TryGetProperty("sdp", out var o) && o.ValueKind == JsonValueKind.String
            ? o.GetString() : null;
        var answer = result.ValueKind == JsonValueKind.Object && result.TryGetProperty("sdp", out var a) && a.ValueKind == JsonValueKind.String
            ? a.GetString() : null;
        negotiatedCodec = XboxSdp.Negotiated(answer);
        Log(XboxSdp.Summary(offer, answer));
    }

    // --- Zamanlayıcılar (Windows'taki DispatcherTimer'lar); bağlantı kapanınca connectionTimers ile durur ---

    private void Every(TimeSpan interval, Func<bool> tick)
    {
        CancellationToken token;
        lock (gate)
        {
            if (connectionTimers is null) return;
            token = connectionTimers.Token;
        }
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(interval);
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                    if (!tick()) return;
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>ICE değişiminden görüntü kanalı açılana kadar süre sınırı (<see cref="XboxConnectWatch"/>).</summary>
    private void StartConnectWatch()
    {
        var started = Environment.TickCount64;
        var ended = playerEnded;
        Every(TimeSpan.FromSeconds(1), () =>
        {
            if (playerEnded != ended || Interlocked.Read(ref connectedAt) != 0) return false;
            if (Environment.TickCount64 - started < (long)XboxConnectWatch.ConnectLimit.TotalMilliseconds) return true;
            var limit = $"Xbox ile görüntü bağlantısı {(long)XboxConnectWatch.ConnectLimit.TotalSeconds} sn içinde kurulamadı (ICE)";
            Log($"bağlantı sınırı: {limit}; bağlantı kapatılıyor");
            End(limit, XboxEndCause.Timeout, ended);
            return false;
        });
    }

    /// <summary>Bağlantıdan sonra 500 ms'de bir: görüntü gelene kadar anahtar kare isteği ve getStats tanısı.</summary>
    private void StartFirstFrameWatch()
    {
        XboxFirstFrameWatch current;
        IXboxPlayer? view;
        lock (gate)
        {
            current = watch = new XboxFirstFrameWatch();
            lastAudioOnly = false;
            Interlocked.Exchange(ref connectedAt, Environment.TickCount64);
            view = player;
        }
        Every(TimeSpan.FromMilliseconds(500), () =>
        {
            XboxWatchStep step;
            bool audioOnly;
            lock (gate)
            {
                if (watch != current || player != view || view is null) return false;
                step = current.Tick(TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref connectedAt)), keyframeReady);
                audioOnly = lastAudioOnly;
            }
            if (step.RequestKeyframe)
            {
                if (current.KeyframesRequested == 1) Log("ilk kare bekleniyor: Xbox'tan anahtar kare isteniyor");
                _ = view!.PostAsync("{\"kind\":\"keyframe\"}");
            }
            if (step.LogStats) _ = view!.PostAsync("{\"kind\":\"stats\"}");
            if (step.NoPicture)
            {
                var limit = XboxFirstFrameWatch.NoPictureReason(audioOnly);
                Log($"ilk kare sınırı: {limit}; bağlantı kapatılıyor");
                End(limit, XboxEndCause.Timeout);
                return false;
            }
            return !current.FrameSeen;
        });
    }

    /// <summary>İlk kareden sonra saniyede bir: görüntü kesildiyse uyarı, uzun sürdüyse oturum yeniden kurulur.</summary>
    private void StartPictureWatch()
    {
        XboxPictureWatch current;
        TaskCompletionSource<bool>? ended;
        lock (gate)
        {
            current = pictureWatch = new XboxPictureWatch();
            current.FrameArrived(Environment.TickCount64);
            ended = playerEnded;
        }
        Every(TimeSpan.FromSeconds(1), () =>
        {
            XboxPictureVerdict verdict;
            lock (gate)
            {
                if (pictureWatch != current || playerEnded != ended) return false;
                verdict = current.Tick(Environment.TickCount64);
            }
            switch (verdict.Kind)
            {
                case XboxPictureVerdictKind.Warn:
                    Log($"görüntü kesildi ({XboxPictureWatch.WarnAfterMs / 1000} sn kare yok ya da bağlantı takıldı); toparlanması bekleniyor");
                    StateChanged?.Invoke(SessionState.Disconnected(DisconnectKind.Other, Localizer.Current["No picture from the Xbox. Reconnecting…"]));
                    break;
                case XboxPictureVerdictKind.Recovered:
                    Log("görüntü yeniden geliyor");
                    StateChanged?.Invoke(SessionState.Streaming);
                    break;
                case XboxPictureVerdictKind.Stalled:
                    Log($"{verdict.Reason}; oturum yeniden kuruluyor");
                    End(verdict.Reason ?? Localizer.Current["No picture from the Xbox. Reconnecting…"], XboxEndCause.Network, ended);
                    return false;
            }
            return true;
        });
    }

    /// <summary>WebRTC bağlandıktan sonra 30 sn'de bir Xbox oturumunu canlı tutar (<see cref="XboxKeepalive"/>).</summary>
    private void StartKeepalive()
    {
        var ended = playerEnded;
        var keepalive = new XboxKeepalive();
        CancellationToken token;
        lock (gate)
        {
            if (connectionTimers is null) return;
            token = connectionTimers.Token;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    await Task.Delay(XboxKeepalive.Interval, token);
                    try
                    {
                        await bridge.CallAsync("keepalive");
                        if (keepalive.Failures > 0) Log("canlı tutma yeniden yanıt verdi");
                        keepalive.Succeeded();
                    }
                    catch (Exception error) when (!token.IsCancellationRequested)
                    {
                        var end = keepalive.Failed();
                        Log($"canlı tutma başarısız ({keepalive.Failures}/{XboxKeepalive.MaxFailures}): {XboxStop.Shorten(error.Message)}");
                        var gone = XboxKeepalive.SessionGone(error.Message);
                        bool flowing;
                        lock (gate) flowing = pictureWatch?.IsFlowing(Environment.TickCount64) == true;
                        if (!XboxKeepalive.ShouldEnd(gone, end, flowing))
                        {
                            if (flowing && (gone || end)) Log("görüntü akıyor: canlı tutma hatası yayını kapatmıyor");
                            continue;
                        }
                        End(gone ? $"Xbox oturumu kapattı (canlı tutma: {XboxStop.Shorten(error.Message, 60)})"
                                : Localizer.Current["The Xbox stopped answering keep-alive requests."],
                            gone ? XboxEndCause.Server : XboxEndCause.Timeout, ended);
                        return;
                    }
                }
            }
            catch (OperationCanceledException) { /* Bağlantı kapandı. */ }
        });
    }

    /// <summary>
    /// Kare iş parçacığında çözülür ve okuma hattına verilir; bitince oynatıcıya "frameDone" ile bir sonraki kareye kadar
    /// beklenecek süre gider (<see cref="FrameCadence"/>). Oynatıcı ancak o zaman yeni kare gönderir.
    /// </summary>
    private void OfferFrame(IXboxPlayer from, byte[]? jpeg)
    {
        _ = Task.Run(() =>
        {
            try
            {
                if (jpeg is not null && decode(jpeg, streamSize) is { } frame)
                {
                    Interlocked.Increment(ref connectionFrames);
                    FrameReceived?.Invoke(frame);
                }
            }
            catch
            {
                // Tek bir karenin çözülememesi akışı durdurmaz; sonraki kare okunur.
            }
            finally
            {
                Volatile.Write(ref frameBusy, 0);
                cpu.Report(cadence);
                if (ReferenceEquals(from, player)) _ = from.PostAsync($"{{\"kind\":\"frameDone\",\"nextMs\":{cadence.IntervalMs}}}");
            }
        });
    }

    private void RememberToken(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("userToken", out var refreshed)) return;
        currentToken = refreshed.GetRawText();
        tokenUpdated(currentToken);
    }

    public void Stop()
    {
        if (cancel.IsCancellationRequested) return;
        Log("oturum durduruluyor: bağlantı ve Xbox oturumu kapatılıyor");
        _ = PostPlayerStopAsync();
        cancel.Cancel();
        StateChanged?.Invoke(SessionState.Disconnected(DisconnectKind.Stopped));
    }

    public void ReconnectNow()
    {
        if (!cancel.IsCancellationRequested) lock (gate) playerEnded?.TrySetResult(true);
    }

    /// <summary>Ses yalnız ALSA kipinde çalınır; panelden ayar değişse de kip ortam değişkenindedir.</summary>
    public void SetPlayAudio(bool enabled)
    {
        if (!options.PlayAudio) return;
        var current = player;
        if (current is null) return;
        Log(enabled ? "oyun sesi açıldı (ayar, oturum sürüyor)" : "oyun sesi kapatıldı (ayar, oturum sürüyor)");
        _ = current.PostAsync(JsonSerializer.Serialize(new { kind = "audio", playAudio = enabled }));
    }

    public void Dispose() => Stop();
}

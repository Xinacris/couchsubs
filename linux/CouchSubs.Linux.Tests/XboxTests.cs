// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using CouchSubs.Core;
using CouchSubs.Linux.Xbox;
using CouchSubs.RemotePlay;
using CouchSubs.Shell;

namespace CouchSubs.Linux.Tests;

/// <summary>
/// Docker'ın test aşamasında <c>COUCHSUBS_REQUIRE_NATIVE_TESTS=1</c>: Leptonica, Node ve başsız Chromium kuruludur, onlara
/// bağlı testler atlanmaz. Geliştirici makinesinde biri yoksa o test yalnız kendi parçasını sınar.
/// </summary>
internal static class Native
{
    public static bool Required => Environment.GetEnvironmentVariable("COUCHSUBS_REQUIRE_NATIVE_TESTS") == "1";

    public static bool Has(bool available, string what)
    {
        if (!available && Required) Assert.Fail($"{what} bu ortamda olmalıydı (COUCHSUBS_REQUIRE_NATIVE_TESTS=1)");
        return available;
    }
}

public sealed class XboxOptionsTests
{
    [Theory]
    [InlineData(null, null, XboxAudioMode.Off, 1280, 720)]
    [InlineData("ALSA", "1080", XboxAudioMode.Alsa, 1920, 1080)]
    [InlineData(" strip ", "1080p", XboxAudioMode.Strip, 1920, 1080)]
    [InlineData("loud", "4k", XboxAudioMode.Off, 1280, 720)]
    public void OrtamDegiskenleriOkunur(string? audio, string? resolution, XboxAudioMode mode, int width, int height)
    {
        var options = XboxOptions.Parse(audio, resolution);
        Assert.Equal(new XboxOptions(mode, width, height), options);
        Assert.Equal(mode == XboxAudioMode.Alsa, options.PlayAudio);
    }

    [Fact]
    public void SesBolumuInactiveOlurGoruntuDegismez()
    {
        const string offer = "v=0\r\nm=audio 9 UDP/TLS/RTP/SAVPF 111\r\na=mid:0\r\na=recvonly\r\na=rtpmap:111 opus/48000/2\r\n" +
                             "m=video 9 UDP/TLS/RTP/SAVPF 102\r\na=mid:1\r\na=recvonly\r\na=rtpmap:102 H264/90000\r\n";
        var silenced = XboxSdpAudio.Silence(offer);
        var lines = silenced.Split("\r\n");
        var video = Array.IndexOf(lines, "m=video 9 UDP/TLS/RTP/SAVPF 102");
        Assert.Contains("a=inactive", lines[..video]);
        Assert.DoesNotContain("a=recvonly", lines[..video]);
        Assert.Contains("a=recvonly", lines[video..]);
        Assert.Equal(offer.Split("\r\n").Length, lines.Length);
    }

    [Fact]
    public void YonSatiriYoksaEklenir()
    {
        var silenced = XboxSdpAudio.Silence("v=0\nm=audio 9 RTP 111\na=mid:0\nm=application 9 DTLS 5000\na=mid:1\n");
        Assert.Equal("v=0\nm=audio 9 RTP 111\na=mid:0\na=inactive\nm=application 9 DTLS 5000\na=mid:1\n", silenced);
    }

    [Fact]
    public void IslemciSatiriOkunur()
    {
        Assert.Equal((5UL + 2UL, 10UL + 0 + 3 + 5 + 2 + 1 + 1 + 0), LinuxCpuLoad.Parse("cpu  10 0 3 5 2 1 1 0 0 0"));
        Assert.Null(LinuxCpuLoad.Parse("cpu0 1 2 3 4"));
    }
}

public sealed class XboxFrameTests
{
    /// <summary>16x8 JPEG: sol yarısı kırmızı, sağ yarısı mavi.</summary>
    internal const string RedBlueJpeg =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4gHYSUNDX1BST0ZJTEUAAQEAAAHIAAAAAAQwAABtbnRyUkdCIFhZWiAH4AABAAEAAAAAAABhY3NwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAA9tYAAQAAAADTLQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAlkZXNjAAAA8AAAACRyWFlaAAABFAAAABRnWFlaAAABKAAAABRiWFlaAAABPAAAABR3dHB0AAABUAAAABRyVFJDAAABZAAAAChnVFJDAAABZAAAAChiVFJDAAABZAAAAChjcHJ0AAABjAAAADxtbHVjAAAAAAAAAAEAAAAMZW5VUwAAAAgAAAAcAHMAUgBHAEJYWVogAAAAAAAAb6IAADj1AAADkFhZWiAAAAAAAABimQAAt4UAABjaWFlaIAAAAAAAACSgAAAPhAAAts9YWVogAAAAAAAA9tYAAQAAAADTLXBhcmEAAAAAAAQAAAACZmYAAPKnAAANWQAAE9AAAApbAAAAAAAAAABtbHVjAAAAAAAAAAEAAAAMZW5VUwAAACAAAAAcAEcAbwBvAGcAbABlACAASQBuAGMALgAgADIAMAAxADb/2wBDAAEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQH/2wBDAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQH/wAARCAAIABADAREAAhEBAxEB/8QAFAABAAAAAAAAAAAAAAAAAAAACf/EABQQAQAAAAAAAAAAAAAAAAAAAAD/xAAWAQEBAQAAAAAAAAAAAAAAAAALCQr/xAAUEQEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIRAxEAPwAX0p2/gQ5VAa+//9k=";

    [Fact]
    public void DataUrlCozulur()
    {
        var bytes = JpegFrames.FromDataUrl("data:image/jpeg;base64," + RedBlueJpeg);
        Assert.NotNull(bytes);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xD8, bytes[1]);
        Assert.Equal(bytes, JpegFrames.FromDataUrl(RedBlueJpeg));
        Assert.Null(JpegFrames.FromDataUrl("data:image/jpeg;base64,***"));
        Assert.Null(JpegFrames.FromDataUrl(null));
    }

    [Fact]
    public void JpegBgraKareOlur()
    {
        if (!Native.Has(JpegFrames.Available, "Leptonica")) return;
        var frame = JpegFrames.Decode(Convert.FromBase64String(RedBlueJpeg), "1280×720");
        Assert.NotNull(frame);
        Assert.Equal((16, 8, 64), (frame.Width, frame.Height, frame.Stride));
        Assert.Contains("1280×720", frame.Source);
        // BGRA: sol yarı kırmızı (R yüksek, B düşük), sağ yarı mavi.
        var left = 4 * 16 + 2 * 4;
        var right = 4 * 16 + 13 * 4;
        Assert.True(frame.Pixels[left + 2] > 180 && frame.Pixels[left] < 90, "sol yarı kırmızı olmalı");
        Assert.True(frame.Pixels[right] > 180 && frame.Pixels[right + 2] < 90, "sağ yarı mavi olmalı");
        Assert.Equal(255, frame.Pixels[left + 3]);
        Assert.Null(JpegFrames.Decode([1, 2, 3], "?"));
    }
}

/// <summary>Sahte köprü: çağrıları sırayla tutar, yanıtları testin verdiği işlevden alır.</summary>
internal sealed class FakeBridge(Func<string, JsonElement?, JsonElement>? answer = null) : IXboxBridgeCalls
{
    public ConcurrentQueue<(string Command, JsonElement? Args)> Calls { get; } = new();
    public List<string> Restored { get; } = [];

    public Task RestoreAsync(string token)
    {
        lock (Restored) Restored.Add(token);
        return Task.CompletedTask;
    }

    public Task<JsonElement> CallAsync(string command, object? args = null)
    {
        var element = args is null ? (JsonElement?)null : JsonSerializer.SerializeToElement(args);
        Calls.Enqueue((command, element));
        return Task.FromResult(answer?.Invoke(command, element) ?? Default(command));
    }

    public string[] Commands => [.. Calls.Select(call => call.Command)];

    public static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static JsonElement Default(string command) => command switch
    {
        "start" => Json(new { sessionId = "abcdef1234567890", closedStale = true, userToken = new { token = "yeni" } }),
        "status" => Json(new { state = "Provisioned" }),
        "stop" => Json(new { closed = true }),
        "sdp" => Json(new { sdp = "v=0\r\nm=video 9 UDP/TLS/RTP/SAVPF 102\r\na=rtpmap:102 H264/90000\r\n" }),
        _ => Json(new { }),
    };
}

/// <summary>Sahte oynatıcı sayfası: gönderilen iletileri tutar, sayfadan ileti üretir.</summary>
internal sealed class FakePlayer : IXboxPlayer
{
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ConcurrentQueue<JsonElement> Posts { get; } = new();
    public bool Disposed { get; private set; }
    public event Action<JsonElement>? Message;
    public Task Closed => closed.Task;

    public Task PostAsync(string json)
    {
        if (!Disposed) Posts.Enqueue(JsonDocument.Parse(json).RootElement.Clone());
        return Task.CompletedTask;
    }

    public void Send(object message) => Message?.Invoke(JsonSerializer.SerializeToElement(message));

    public void Crash() => closed.TrySetResult();

    public string[] Kinds => [.. Posts.Select(post => post.GetProperty("kind").GetString()!)];

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        closed.TrySetResult();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Oturumun açılıp kapanması, eski oturumun kapatılması, yeniden bağlanma ve kare taşıma (sahte köprü ve oynatıcıyla).</summary>
[Collection("Xbox oturumu")]
public sealed class XboxSessionTests
{
    private static readonly XboxConsole Console = new("F4000000000000", "Salon", "XboxSeriesX", true);

    private sealed class Harness
    {
        public readonly FakeBridge Bridge;
        public readonly ConcurrentQueue<FakePlayer> Players = new();
        public readonly ConcurrentQueue<string> Lines = new();
        public readonly ConcurrentQueue<SessionState> States = new();
        public readonly ConcurrentQueue<Frame> Frames = new();
        public readonly List<string> Tokens = [];
        public readonly LinuxXboxStreamSession Session;

        public Harness(XboxAudioMode audio = XboxAudioMode.Off, Func<string, JsonElement?, JsonElement>? answer = null,
                       Func<byte[], string, Frame?>? decode = null)
        {
            Bridge = new FakeBridge(answer);
            Session = new LinuxXboxStreamSession(Bridge, Console, "{\"token\":\"eski\"}", token => { lock (Tokens) Tokens.Add(token); },
                _ =>
                {
                    var player = new FakePlayer();
                    Players.Enqueue(player);
                    return Task.FromResult<IXboxPlayer>(player);
                },
                new XboxOptions(audio, 1280, 720), legacyFrameRate: false,
                decode ?? ((bytes, size) => new Frame(new byte[16], 2, 2, 8) { Source = size }),
                line => Lines.Enqueue(line));
            Session.StateChanged += States.Enqueue;
            Session.FrameReceived += Frames.Enqueue;
        }

        public FakePlayer Player(int index = 0) => Players.ElementAt(index);
    }

    private static async Task Until(Func<bool> condition, string what, int seconds = 10)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(seconds)) Assert.Fail("Beklenen olmadı: " + what);
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task AcilirGoruntuGelirDurdurulunca_KaynaklarBirakilir()
    {
        var h = new Harness();
        h.Session.Start();
        await Until(() => h.Players.Count == 1 && h.Player().Kinds.Contains("start"), "oynatıcı açılıp start almalı");

        var start = h.Player().Posts.First(post => post.GetProperty("kind").GetString() == "start");
        Assert.False(start.GetProperty("playAudio").GetBoolean());
        Assert.False(start.GetProperty("legacyFrameRate").GetBoolean());
        Assert.Equal(["start", "status"], h.Bridge.Commands);
        Assert.Contains(h.Lines, line => line.Contains("önceki oturum Xbox'ta açık kalmıştı"));
        Assert.Equal(["{\"token\":\"yeni\"}"], h.Tokens);

        h.Player().Send(new { kind = "state", state = "connected" });
        h.Player().Send(new { kind = "firstFrame", width = 1280, height = 720 });
        await Until(() => h.States.Contains(SessionState.Streaming), "ilk karede Streaming");

        h.Session.Stop();
        await h.Session.Run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("stop", h.Player().Kinds);
        Assert.True(h.Player().Disposed);
        Assert.Equal(["start", "status", "stop"], h.Bridge.Commands);
        Assert.Contains(h.Lines, line => line == "oturum kapatıldı");
        Assert.Equal(SessionPhase.Disconnected, h.States.Last().Phase);
        Assert.Equal(DisconnectKind.Stopped, h.States.Last().Reason?.Kind);
        Assert.False(h.Session.HasGivenUp);
    }

    [Fact]
    public async Task KapatilamayanEskiOturumGunluge_Yazilir()
    {
        var h = new Harness(answer: (command, _) => command == "start"
            ? FakeBridge.Json(new { sessionId = "s2", closedStale = false })
            : command == "status" ? FakeBridge.Json(new { state = "Provisioned" }) : FakeBridge.Json(new { }));
        h.Session.Start();
        await Until(() => h.Players.Count == 1, "oynatıcı açılmalı");
        Assert.Contains(h.Lines, line => line.Contains("kapatılamadı; bir sonraki denemede yeniden kapatılacak"));
        h.Session.Stop();
        await h.Session.Run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task YeniOturum_EskisininKapanisiniBekler()
    {
        var first = new Harness();
        first.Session.Start();
        await Until(() => first.Players.Count == 1, "ilk oynatıcı");
        var second = new Harness();
        first.Session.Stop();
        second.Session.Start();
        await Until(() => second.Players.Count == 1, "ikinci oynatıcı");
        // İkinci oturumun "start"ı birincinin "stop"undan (DELETE) sonra gider: köprü eski oturumu kapatmadan yenisini açmaz.
        Assert.Contains("stop", first.Bridge.Commands);
        Assert.True(first.Player().Disposed);
        second.Session.Stop();
        await second.Session.Run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task GoruntuDusunce_OturumYenidenKurulur()
    {
        var h = new Harness();
        h.Session.Start();
        await Until(() => h.Players.Count == 1, "ilk oynatıcı");
        h.Player().Send(new { kind = "state", state = "connected" });
        h.Player().Send(new { kind = "firstFrame", width = 1280, height = 720 });
        await Until(() => h.States.Contains(SessionState.Streaming), "Streaming");

        h.Player().Send(new { kind = "peer", state = "failed" });
        // Kapanış: oynatıcıya stop, tarayıcı kapanır, Xbox'ta oturum kapatılır; XboxRetryPlan'ın ilk beklemesinden sonra yeniden açılır.
        await Until(() => h.Players.Count == 2, "ikinci bağlantı", seconds: 20);
        Assert.True(h.Player(0).Disposed);
        Assert.Equal(["start", "status", "stop", "start", "status"], h.Bridge.Commands);
        Assert.Contains(h.States, state => state.Phase == SessionPhase.Disconnected && state.Reason?.Kind == DisconnectKind.Other);
        Assert.Contains(h.Lines, line => line.Contains("kapanma nedeni"));

        h.Session.Stop();
        await h.Session.Run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(h.Player(1).Disposed);
        Assert.Equal("stop", h.Bridge.Commands.Last());
    }

    [Fact]
    public async Task TarayiciCokerse_BaglantiKapanirVeYenidenDenenir()
    {
        var h = new Harness();
        h.Session.Start();
        await Until(() => h.Players.Count == 1, "ilk oynatıcı");
        h.Player().Crash();
        await Until(() => h.Players.Count == 2, "çöken tarayıcıdan sonra yeni bağlantı", seconds: 20);
        h.Session.Stop();
        await h.Session.Run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Kareler_CozulupOkumayaGider_VeOynaticiyaFrameDoneDoner()
    {
        var decoded = new ConcurrentQueue<(int Length, string Size)>();
        var h = new Harness(decode: (bytes, size) =>
        {
            decoded.Enqueue((bytes.Length, size));
            return new Frame(new byte[16], 2, 2, 8) { Source = size };
        });
        h.Session.Start();
        await Until(() => h.Players.Count == 1, "oynatıcı");
        h.Player().Send(new { kind = "state", state = "connected" });
        h.Player().Send(new { kind = "firstFrame", width = 1280, height = 720 });
        h.Player().Send(new { kind = "frame", image = "data:image/jpeg;base64," + XboxFrameTests.RedBlueJpeg });
        await Until(() => h.Frames.Count == 1 && h.Player().Kinds.Contains("frameDone"), "kare ve frameDone");

        Assert.Equal(Convert.FromBase64String(XboxFrameTests.RedBlueJpeg).Length, decoded.Single().Length);
        Assert.Equal("1280×720", decoded.Single().Size);
        var done = h.Player().Posts.First(post => post.GetProperty("kind").GetString() == "frameDone");
        Assert.InRange(done.GetProperty("nextMs").GetInt32(), FrameCadence.BaseIntervalMs, FrameCadence.MaxIntervalMs);

        // Çözülemeyen kare akışı durdurmaz; oynatıcı yine frameDone alır.
        h.Player().Send(new { kind = "frame", image = "bozuk" });
        await Until(() => h.Player().Kinds.Count(kind => kind == "frameDone") == 2, "bozuk karede de frameDone");
        h.Session.Stop();
        await h.Session.Run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task OynaticiYalnizElSikismaKomutlariniCagirabilir_StripKipindeSesKapatilir()
    {
        var h = new Harness(XboxAudioMode.Strip);
        h.Session.Start();
        await Until(() => h.Players.Count == 1, "oynatıcı");
        h.Player().Send(new { kind = "rpc", id = 1, command = "consoles" });
        h.Player().Send(new { kind = "rpc", id = 2, command = "sdp", args = new { sdp = "v=0\r\nm=audio 9 RTP 111\r\na=recvonly\r\nm=video 9 RTP 102\r\na=recvonly\r\n" } });
        await Until(() => h.Player().Kinds.Count(kind => kind == "reply") == 2, "iki yanıt");

        var replies = h.Player().Posts.Where(post => post.GetProperty("kind").GetString() == "reply").ToDictionary(post => post.GetProperty("id").GetInt32());
        Assert.True(replies[1].TryGetProperty("error", out _));
        Assert.DoesNotContain("consoles", h.Bridge.Commands);
        Assert.Contains("H264", replies[2].GetProperty("value").GetProperty("sdp").GetString());
        var sent = h.Bridge.Calls.Single(call => call.Command == "sdp").Args!.Value.GetProperty("sdp").GetString()!;
        Assert.Contains("m=audio 9 RTP 111\r\na=inactive", sent);
        Assert.Contains("m=video 9 RTP 102\r\na=recvonly", sent);
        h.Session.Stop();
        await h.Session.Run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task XboxYayiniReddederse_YenidenDenenmez()
    {
        var h = new Harness(answer: (command, _) => command switch
        {
            "start" => FakeBridge.Json(new { sessionId = "s3" }),
            "status" => FakeBridge.Json(new { state = "Failed", errorDetails = new { code = "0x8007139F", message = "busy" } }),
            _ => FakeBridge.Json(new { }),
        });
        h.Session.Start();
        await h.Session.Run.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(h.Session.HasGivenUp);
        Assert.Empty(h.Players);
        Assert.Equal(["start", "status", "stop"], h.Bridge.Commands);
        var last = h.States.Last();
        Assert.Equal(DisconnectKind.Refused, last.Reason?.Kind);
        Assert.False(string.IsNullOrWhiteSpace(last.Reason?.Detail));
    }
}

/// <summary>Xbox jetonu ve seçilen Xbox yalnız sahibinin okuyabildiği secure.json'da durur; başka dosya oluşmaz.</summary>
public sealed class XboxTokenStoreTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "couchsubs-xbox-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void JetonVeXboxYalnizSecureJsondaDurur()
    {
        var path = Path.Combine(folder, "secure.json");
        var store = new FileAppStore(path);
        const string token = "{\"token\":\"gizli-jeton\",\"refresh_token\":\"r\"}";
        var console = new XboxConsole("F4000000000000", "Oturma Odası", "XboxSeriesS", true);
        store.Save(StoreKeys.XboxToken, token);
        store.Save(StoreKeys.XboxConsole, console);

        var reopened = new FileAppStore(path);
        Assert.Equal(token, reopened.Load<string>(StoreKeys.XboxToken));
        Assert.Equal(console, reopened.Load<XboxConsole>(StoreKeys.XboxConsole));
        Assert.Equal([path], Directory.GetFiles(folder));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        reopened.Remove(StoreKeys.XboxToken);
        Assert.Null(new FileAppStore(path).Load<string>(StoreKeys.XboxToken));
        Assert.DoesNotContain("gizli-jeton", File.ReadAllText(path));
    }
}

/// <summary>Köprünün ön yüklemesi (xbox-resolution.cjs) ve gerçek oynatıcı sayfası (player.html) başsız Chromium'da.</summary>
public sealed class XboxPlayerHostTests
{
    private static string Bridge(string file) => Path.Combine(PlaywrightXboxPlayer.Folder, file);

    private static string? Node()
    {
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':'))
            if (File.Exists(Path.Combine(folder, "node"))) return Path.Combine(folder, "node");
        return null;
    }

    [Fact]
    public async Task OnYukleme_XboxaBildirilenEkranBoyutunuDegistirir()
    {
        var node = Node();
        if (!Native.Has(node is not null && File.Exists(Bridge("xbox-resolution.cjs")), "Node ve xbox-resolution.cjs")) return;
        var info = new ProcessStartInfo(node!) { RedirectStandardOutput = true, UseShellExecute = false };
        info.ArgumentList.Add("-e");
        info.ArgumentList.Add("""
            const { patchHeaders } = require(process.argv[1]);
            const device = JSON.stringify({ dev: { displayInfo: { dimensions: { widthInPixels: 1920, heightInPixels: 1080 } } } });
            const patched = patchHeaders({ Authorization: 'x', 'X-MS-Device-Info': device });
            process.stdout.write(JSON.stringify([patched.Authorization, JSON.parse(patched['X-MS-Device-Info']).dev.displayInfo.dimensions,
              patchHeaders({ Accept: 'a' }).Accept]));
            """);
        info.ArgumentList.Add(Bridge("xbox-resolution.cjs"));
        info.Environment["COUCHSUBS_XBOX_WIDTH"] = "1280";
        info.Environment["COUCHSUBS_XBOX_HEIGHT"] = "720";
        using var process = Process.Start(info)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal("[\"x\",{\"widthInPixels\":1280,\"heightInPixels\":720},\"a\"]", output);
    }

    /// <summary>720p'de oturum isteğinin osName'i 'android' olur (Xbox 2560x1440 göndermesin); başka istekler değişmez.</summary>
    [Theory]
    [InlineData("720", "[\"android\",\"windows\",\"x\"]")]
    [InlineData("1080", "[\"windows\",\"windows\",\"x\"]")]
    public async Task OnYukleme_720pOturumIsteginiAndroidOlarakBildirir(string height, string expected)
    {
        var node = Node();
        if (!Native.Has(node is not null && File.Exists(Bridge("xbox-resolution.cjs")), "Node ve xbox-resolution.cjs")) return;
        var info = new ProcessStartInfo(node!) { RedirectStandardOutput = true, UseShellExecute = false };
        info.ArgumentList.Add("-e");
        info.ArgumentList.Add("""
            const { patchBody } = require(process.argv[1]);
            const body = JSON.stringify({ serverId: 'F4', settings: { osName: 'windows', sdkType: 'web' } });
            process.stdout.write(JSON.stringify([
              JSON.parse(patchBody('https://x/v5/sessions/home/play', body)).settings.osName,
              JSON.parse(patchBody('https://x/v5/sessions/home/abc/state', body)).settings.osName,
              patchBody('https://x/v5/sessions/home/play', 'x')]));
            """);
        info.ArgumentList.Add(Bridge("xbox-resolution.cjs"));
        info.Environment["COUCHSUBS_XBOX_WIDTH"] = height == "720" ? "1280" : "1920";
        info.Environment["COUCHSUBS_XBOX_HEIGHT"] = height;
        using var process = Process.Start(info)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(expected, output);
    }

    /// <summary>
    /// player.html değiştirilmeden başsız Chromium'da açılır, WebView2 taklidi üstünden "start" alır ve köprüye H.264 içeren
    /// bir SDP teklifiyle "sdp" RPC'si gönderir; dış STUN sunucuları teklife girmez.
    /// </summary>
    [Fact]
    public async Task GercekOynatici_ChromiumdaH264TeklifiGonderir()
    {
        if (!Native.Has(File.Exists(Bridge("player.html")) && File.Exists(Bridge("player.js")), "xbox-bridge/dist (player.html, player.js)")) return;
        IXboxPlayer player;
        try { player = await PlaywrightXboxPlayer.OpenAsync(XboxOptions.Default, CancellationToken.None); }
        catch (Microsoft.Playwright.PlaywrightException error) when (!Native.Required && error.Message.Contains("Executable doesn't exist"))
        {
            return; // Tarayıcı bu makinede kurulu değil (couchsubs --install-browser).
        }
        await using var _ = player;
        var rpc = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new ConcurrentQueue<string>();
        player.Message += message =>
        {
            var kind = message.GetProperty("kind").GetString();
            if (kind == "rpc") rpc.TrySetResult(message);
            if (kind is "log" or "state") errors.Enqueue(message.GetRawText());
        };
        await player.PostAsync(JsonSerializer.Serialize(new { kind = "start", legacyFrameRate = false, playAudio = false }));
        var request = await rpc.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("sdp", request.GetProperty("command").GetString());
        var offer = request.GetProperty("args").GetProperty("sdp").GetString()!;
        Assert.Contains("m=video", offer);
        Assert.Contains(XboxSdp.VideoCodecs(offer), codec => codec.StartsWith("H264", StringComparison.Ordinal));
        Assert.DoesNotContain("stun.l.google.com", offer);
        Assert.DoesNotContain(errors, line => line.Contains("\"error\""));
        await player.PostAsync("{\"kind\":\"stop\"}");
    }
}

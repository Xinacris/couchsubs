// SPDX-License-Identifier: AGPL-3.0-only

using System.Net;
using System.Text;
using CouchSubs.Core;

namespace CouchSubs.Linux.Tests;

public sealed class OnlineKeyTests
{
    private const string GeminiKey = "AIzaSyA1b2C3d4E5f6G7h8I9j0K1l2M3n4O5p6Q";
    // AI Studio'nun yeni "Auth key" biçimi (sahte; uzunluk ve karakterler gerçeğine benzer).
    private const string AuthKey = "AQ.Ab1CdEfGhIjKlMnOpQrStUvWxYz0123456789-_aBcDeFgHiJk";

    [Fact]
    public void AnahtarinHizmetiOnekindenBelli()
    {
        Assert.Equal(39, GeminiKey.Length);
        Assert.Equal(OnlineKeys.Gemini, OnlineKeys.Engine(GeminiKey));
        Assert.Equal(OnlineKeys.Gemini, OnlineKeys.Engine("  " + GeminiKey + "​ "));
        Assert.Equal(OnlineKeys.Gemini, OnlineKeys.Engine(AuthKey));
        Assert.Equal(OnlineKeys.Gemini, OnlineKeys.Engine(" " + AuthKey + "\n"));
        Assert.Equal(OnlineKeys.Claude, OnlineKeys.Engine("sk-ant-api03-abc"));
        Assert.Equal(OnlineKeys.DeepL, OnlineKeys.Engine("0f1e2d3c-aaaa-bbbb-cccc-123456789abc:fx"));
        Assert.Equal(OnlineKeys.DeepL, OnlineKeys.Engine("aiza-küçük-harfle-deepl-değil"));
    }

    [Fact]
    public void GeminiAnahtarBicimiIstekGondermedenDenetlenir()
    {
        Assert.True(GeminiTranslator.IsWellFormedKey(GeminiKey));
        Assert.True(GeminiTranslator.IsWellFormedKey(" " + GeminiKey + "\n"));
        Assert.False(GeminiTranslator.IsWellFormedKey(GeminiKey[..30]));
        Assert.False(GeminiTranslator.IsWellFormedKey(GeminiKey + "X"));
        Assert.False(GeminiTranslator.IsWellFormedKey(GeminiKey[..38] + "!"));
        Assert.True(GeminiTranslator.IsWellFormedKey(AuthKey));
        Assert.True(GeminiTranslator.IsWellFormedKey(" " + AuthKey + "\u200b"));
        Assert.False(GeminiTranslator.IsWellFormedKey("AQ.kisa"));
        Assert.False(GeminiTranslator.IsWellFormedKey(AuthKey + "!"));
    }

    [Fact]
    public async Task BicimiBozukAnahtardaHizmeteGidilmez()
    {
        var check = await GeminiTranslator.CheckAsync("AIzaKISA", new HttpClient(new FakeGemini((Func<HttpRequestMessage, CancellationToken, HttpResponseMessage>)((_, _) => throw new InvalidOperationException("istek gitmemeliydi")))));
        Assert.Equal(OnlineKeyState.Invalid, check.State);
        Assert.Equal(OnlineKeyReason.MalformedKey, check.Reason);
    }

    [Fact]
    public async Task GecersizAnahtariGoogleReddederseGecersizSayilir()
    {
        var http = new HttpClient(new FakeGemini((_, _) => FakeGemini.Json(HttpStatusCode.BadRequest,
            """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""")));
        Assert.Equal(OnlineKeyState.Invalid, (await GeminiTranslator.CheckAsync(GeminiKey, http)).State);
    }

    [Fact]
    public void VarsayilanModelUcretsizKatmaninEnUcuzu()
    {
        var id = GeminiTranslator.ModelId("");
        var model = AiProvider.Gemini.Models().Single(m => m.Id == id);
        Assert.True(model.FreeTier);
        Assert.Contains("lite", id, StringComparison.OrdinalIgnoreCase);
        // Listede olan model seçilebilir; olmayan varsayılana döner (AiTranslator listede olmayanı kabul etmez).
        var other = AiProvider.Gemini.Models().Last().Id;
        Assert.Equal(other, GeminiTranslator.ModelId(other));
        Assert.Equal(id, GeminiTranslator.ModelId("gemini-yok-boyle-bir-model"));
    }
}

public sealed class GeminiTranslatorTests
{
    private static string Key(int n) => "AIza" + n.ToString("D35");

    private static string Ok(string turkish) =>
        "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":" + System.Text.Json.JsonSerializer.Serialize("[\"" + turkish + "\"]") + "}]}}]}";

    private static string Limited(string quotaId, string retryDelay) => $$$"""
        {"error":{"code":429,"message":"You exceeded your current quota.","status":"RESOURCE_EXHAUSTED","details":[
          {"@type":"type.googleapis.com/google.rpc.QuotaFailure","violations":[{"quotaId":"{{{quotaId}}}","quotaValue":"15"}]},
          {"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"{{{retryDelay}}}"}]}}
        """;

    private static GeminiTranslator Make(int key, FakeGemini gemini, ITextTranslator fallback, Func<DateTimeOffset>? now = null, TimeSpan? timeout = null) =>
        new(Key(key), fallback, "", gemini, timeout ?? TimeSpan.FromSeconds(3), now, new RequestBudget(int.MaxValue));

    [Fact]
    public async Task CevirilenSatirGeminiden()
    {
        using var gemini = Make(1, new FakeGemini((_, _) => FakeGemini.Json(HttpStatusCode.OK, Ok("Gidelim."))), new Local());
        Assert.Equal("Gidelim.", await gemini.TranslateAsync("Let's go."));
    }

    [Fact]
    public async Task DakikalikKotadaSatirYerelModeleDuserVeBeklemeBoyuncaGeminiDenenmez()
    {
        var calls = 0;
        var fake = new FakeGemini((_, _) => ++calls == 1
            ? FakeGemini.Json(HttpStatusCode.TooManyRequests, Limited("GenerateRequestsPerMinutePerProjectPerModel-FreeTier", "1s"))
            : FakeGemini.Json(HttpStatusCode.OK, Ok("Gidelim.")));
        using var gemini = Make(2, fake, new Local());

        Assert.Equal("yerel: Let's go.", await gemini.TranslateAsync("Let's go."));
        Assert.True(gemini.Resting);
        Assert.Contains(Log.Tail(), line => line.Contains(GeminiTranslator.QuotaMessage));
        // Bekleme sürerken istek gönderilmez (Google'ı dövmeyiz).
        Assert.Equal("yerel: Stay close.", await gemini.TranslateAsync("Stay close."));
        Assert.Equal("yerel: Now.", await gemini.TranslateAsync("Now."));
        Assert.Equal(1, calls);

        // retryDelay (1 sn) geçince Gemini yeniden denenir.
        await Task.Delay(TimeSpan.FromSeconds(1.3));
        Assert.False(gemini.Resting);
        Assert.Equal("Gidelim.", await gemini.TranslateAsync("We go now."));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task GunlukKotadaBirSaatBeklenir()
    {
        var clock = DateTimeOffset.UtcNow;
        var calls = 0;
        var fake = new FakeGemini((_, _) => { calls++; return FakeGemini.Json(HttpStatusCode.TooManyRequests, Limited("GenerateRequestsPerDayPerProjectPerModel-FreeTier", "20s")); });
        using var gemini = Make(3, fake, new Local(), () => clock);

        Assert.Equal("yerel: Hello.", await gemini.TranslateAsync("Hello."));
        clock += TimeSpan.FromMinutes(59);
        Assert.True(gemini.Resting);
        Assert.Equal("yerel: Again.", await gemini.TranslateAsync("Again."));
        Assert.Equal(1, calls);
        clock += TimeSpan.FromMinutes(2);
        Assert.False(gemini.Resting);
    }

    [Fact]
    public async Task YanitGecikirseSatirYerelModeleDuser()
    {
        var fake = new FakeGemini(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return FakeGemini.Json(HttpStatusCode.OK, Ok("Geç."));
        });
        using var gemini = Make(4, fake, new Local(), timeout: TimeSpan.FromMilliseconds(200));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("yerel: Late.", await gemini.TranslateAsync("Late."));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
    }

    [Fact]
    public async Task GeminiSuresindeYanitlarsaOnunCevirisiGosterilir()
    {
        var fake = new FakeGemini(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(150), token);
            return FakeGemini.Json(HttpStatusCode.OK, Ok("Gidelim."));
        });
        using var gemini = Make(5, fake, new Local(), timeout: TimeSpan.FromSeconds(2));
        Assert.Equal("Gidelim.", await gemini.TranslateAsync("Let's go."));
    }

    [Fact]
    public async Task YerelModelGeminiyiBeklemedenCalisir()
    {
        // Yerel model Gemini ile aynı anda başlar: toplam süre bekleme süresi + yerel süre değil, en çok bekleme süresi kadar.
        var fake = new FakeGemini(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return FakeGemini.Json(HttpStatusCode.OK, Ok("Geç."));
        });
        using var gemini = Make(6, fake, new SlowLocal(TimeSpan.FromMilliseconds(400)), timeout: TimeSpan.FromMilliseconds(500));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("yerel: Late.", await gemini.TranslateAsync("Late."));
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(850), watch.Elapsed.ToString());
    }

    [Fact]
    public async Task YerelModelHataVerirseGeminiBeklenir()
    {
        var fake = new FakeGemini(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400), token);
            return FakeGemini.Json(HttpStatusCode.OK, Ok("Gidelim."));
        });
        using var gemini = Make(7, fake, new BrokenLocal(), timeout: TimeSpan.FromMilliseconds(100));
        Assert.Equal("Gidelim.", await gemini.TranslateAsync("Let's go."));
    }

    private sealed class SlowLocal(TimeSpan delay) : ITextTranslator
    {
        public async Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default)
        {
            await Task.Delay(delay, cancellationToken);
            return "yerel: " + text;
        }
    }

    private sealed class BrokenLocal : ITextTranslator
    {
        public Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default) =>
            Task.FromException<string>(new InvalidOperationException("model yok"));
    }

    private sealed class Local : ITextTranslator
    {
        public Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default) => Task.FromResult("yerel: " + text);
    }
}

/// <summary>Gemini'nin yerine yanıt veren sahte işleyici (istek gövdesine bakmaz).</summary>
internal sealed class FakeGemini : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond;

    public FakeGemini(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) => this.respond = (r, t) => Task.FromResult(respond(r, t));

    public FakeGemini(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) => this.respond = respond;

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.StartsWith("https://generativelanguage.googleapis.com/", request.RequestUri!.ToString());
        return respond(request, cancellationToken);
    }
}

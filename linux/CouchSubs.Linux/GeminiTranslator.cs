// SPDX-License-Identifier: AGPL-3.0-only

using System.Net;
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;
using CouchSubs.Translation;

namespace CouchSubs.Linux;

/// <summary>Paneldeki tek anahtar alanına yazılan anahtarın hizmeti: AIza… ya da AQ.… Gemini, sk-ant-… Claude, öteki DeepL.</summary>
internal static class OnlineKeys
{
    public const string Gemini = "Gemini", Claude = "Claude", DeepL = "DeepL";

    public static string Engine(string key) =>
        GeminiTranslator.IsGeminiKey(key) ? Gemini : ClaudeTranslator.IsClaudeKey(key) ? Claude : DeepL;
}

/// <summary>
/// İsteğe bağlı çevrimiçi çeviri: kullanıcının kendi Gemini anahtarıyla. Çeviriyi Windows'un yapay zekâ çevirmeni
/// (<see cref="AiTranslator"/>, <see cref="AiProvider.Gemini"/>) yapar; burada yalnız Linux sunucusunun kuralları var:
/// yanıt 3 sn içinde gelmezse o satırı yerel model çevirir (Claude ile aynı), ücretsiz katmanın 429'unda Google'ın
/// bildirdiği süre (retryDelay) boyunca Gemini hiç denenmez ve bu panel günlüğüne bir kez yazılır.
/// </summary>
internal sealed class GeminiTranslator : ITextTranslator, IOnlineTranslator, IDisposable
{
    /// <summary>Eski biçim Google API anahtarı: "AIza" ve 35 karakter (harf, rakam, - ve _).</summary>
    internal const string KeyPrefix = "AIza";
    private const int KeyLength = 39;
    /// <summary>
    /// AI Studio'nun yeni "Auth key"leri "AQ." ile başlar; uzunluğu belgelenmemiştir (görülenler 50 karakter civarı).
    /// Yerel Gemini adresinde x-goog-api-key başlığıyla çalışır (AiTranslator böyle gönderir).
    /// </summary>
    internal const string AuthKeyPrefix = "AQ.";
    private const int AuthKeyMinLength = 30;
    internal const string QuotaMessage = "Gemini kotası doldu, yerel model kullanılıyor";
    /// <summary>
    /// Gemini'nin satır için beklendiği süre; yerel model aynı anda çevirir ve Gemini yetişmezse onunki gösterilir.
    /// Ölçülen: Flash-Lite 0,4–1,5 sn (bazen 3 sn'yi aşıyor), yerel CTranslate2 0,2–0,7 sn.
    /// </summary>
    internal static readonly TimeSpan LineTimeout = TimeSpan.FromSeconds(1.2);
    /// <summary>Yerel model yoksa ya da hata verirse Gemini'ye tanınan süre (ClaudeTranslator ile aynı).</summary>
    internal static readonly TimeSpan OnlyOnlineTimeout = TimeSpan.FromSeconds(3);
    /// <summary>429 bekleme süresi bildirmezse (ya da gün kotası değilse) bu kadar beklenir.</summary>
    internal static readonly TimeSpan DefaultBackoff = TimeSpan.FromSeconds(60);
    /// <summary>Gün kotası dolunca Gemini bu süre denenmez (gece yarısı Pasifik'te sıfırlanır; saatte bir bakılır).</summary>
    internal static readonly TimeSpan DailyBackoff = TimeSpan.FromHours(1);

    private readonly AiTranslator inner;
    private readonly ITextTranslator? fallback;
    private readonly HttpClient http;
    private readonly QuotaWatch watch;
    private readonly TimeSpan lineTimeout;
    private readonly Func<DateTimeOffset> now;
    private OnlineKeyState? lastLogged;

    public GeminiTranslator(string key, ITextTranslator? fallback, string? model = null)
        : this(key, fallback, model, handler: null, lineTimeout: null, now: null) { }

    /// <param name="handler">Testlerde sahte yanıt veren işleyici; verilmezse gerçek HTTP.</param>
    internal GeminiTranslator(string key, ITextTranslator? fallback, string? model, HttpMessageHandler? handler,
                              TimeSpan? lineTimeout, Func<DateTimeOffset>? now, RequestBudget? budget = null)
    {
        this.fallback = fallback;
        this.now = now ?? (() => DateTimeOffset.UtcNow);
        this.lineTimeout = lineTimeout ?? LineTimeout;
        watch = new QuotaWatch(handler ?? new SocketsHttpHandler(), this.now);
        // Satırın 3 sn'si TranslateAsync'te sayılır; istemcinin süresi "ekranı çevir"in uzun tek isteği içindir.
        http = new HttpClient(watch) { Timeout = AiTranslator.ScreenTimeout };
        inner = new AiTranslator(AiProvider.Gemini, key, ModelId(model), fallback, http, budget: budget);
        watch.Blocked += (until, daily) => Log.Write("çeviri", $"{QuotaMessage} ({(daily ? "günlük kota" : "dakikalık sınır")}; {Math.Max(1, (int)Math.Ceiling((until - this.now()).TotalSeconds))} sn Gemini denenmeyecek)");
    }

    public static bool IsGeminiKey(string key)
    {
        var clean = DeepLKey.Clean(key);
        return clean.StartsWith(KeyPrefix, StringComparison.Ordinal) || clean.StartsWith(AuthKeyPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Biçim denetimi (istek göndermeden): "AIza" + 35 karakter (harf, rakam, - ve _) ya da "AQ." ile başlayan en az
    /// 30 karakter (harf, rakam, ., - ve _).
    /// </summary>
    public static bool IsWellFormedKey(string key)
    {
        var clean = DeepLKey.Clean(key);
        if (clean.StartsWith(KeyPrefix, StringComparison.Ordinal))
            return clean.Length == KeyLength && clean.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        return clean.StartsWith(AuthKeyPrefix, StringComparison.Ordinal) && clean.Length >= AuthKeyMinLength
               && clean.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }

    /// <summary>
    /// Kullanılacak model: COUCHSUBS_GEMINI_MODEL listede varsa o, yoksa listedeki ücretsiz katmanlı en ucuz model
    /// (Flash-Lite önce). Liste Windows ve Mac ile ortaktır (ai-models.json); AiTranslator listede olmayanı kabul etmez.
    /// </summary>
    internal static string ModelId(string? requested = null)
    {
        requested ??= Environment.GetEnvironmentVariable("COUCHSUBS_GEMINI_MODEL");
        var models = AiProvider.Gemini.Models();
        if (!string.IsNullOrWhiteSpace(requested))
        {
            if (models.FirstOrDefault(m => m.Id == requested.Trim()) is { } chosen) return chosen.Id;
            Log.Write("çeviri", $"COUCHSUBS_GEMINI_MODEL={requested.Trim()} listede yok ({string.Join(", ", models.Select(m => m.Id))}); varsayılan kullanılıyor");
        }
        var free = models.Where(m => m.FreeTier).ToList();
        var pick = free.FirstOrDefault(m => m.Id.Contains("lite", StringComparison.OrdinalIgnoreCase))
                   ?? free.FirstOrDefault(m => m.Id.Contains("flash", StringComparison.OrdinalIgnoreCase))
                   ?? free.FirstOrDefault() ?? AiProvider.Gemini.DefaultModel();
        return pick.Id;
    }

    public string Model => inner.Model.Id;

    public bool TranslatesTogether => inner.TranslatesTogether;

    public void NoteSpeaker(string name) => inner.NoteSpeaker(name);

    public string? CachedTranslation(string text) => inner.CachedTranslation(text);

    public IReadOnlyList<SpokenLine> SpokenLines(string text) => inner.SpokenLines(text);

    public event Action<OnlineKeyState?>? FailureChanged
    {
        add => inner.FailureChanged += value;
        remove => inner.FailureChanged -= value;
    }

    public OnlineKeyState? LastError => inner.LastError;

    public bool LastLineWasRateLimited => Resting || inner.LastLineWasRateLimited;

    /// <summary>429 sonrası bekleme sürüyor: Gemini'ye istek gönderilmez.</summary>
    internal bool Resting => now() < watch.Until;

    public async Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var started = Environment.TickCount64;
        if (fallback is null)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(OnlyOnlineTimeout);
            var only = await inner.TranslateAsync(text, limit.Token);
            NoteOutcome(Environment.TickCount64 - started);
            return only;
        }
        if (Resting) return await fallback.TranslateAsync(text, cancellationToken);
        if (inner.CachedTranslation(text) is { } cached) return cached;

        // Yarış: Gemini ile yerel model aynı anda başlar. Gemini süresi içinde yanıtlarsa onun çevirisi, yoksa
        // (zaten hazırlanmış) yerel çeviri gösterilir; eskiden yerel model ancak 3 sn bekledikten sonra başlıyordu.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var online = inner.TranslateAsync(text, stop.Token);
        var local = fallback.TranslateAsync(text, cancellationToken);
        if (await Task.WhenAny(online, Task.Delay(lineTimeout, cancellationToken)) == online && online.IsCompletedSuccessfully)
        {
            NoteOutcome(Environment.TickCount64 - started);
            Observe(local);
            return online.Result;
        }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var translated = await local;
            if (!online.IsCompleted)
            {
                stop.Cancel();
                Log.Write("çeviri", $"Gemini {lineTimeout.TotalSeconds:0.#} sn içinde yanıt vermedi; yerel çeviri gösterildi");
            }
            Observe(online);
            return translated;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Yerel model hazır değil (indirilmemiş, açılamadı): Gemini'ye eski 3 sn'lik süre tanınır.
            var left = OnlyOnlineTimeout - TimeSpan.FromMilliseconds(Environment.TickCount64 - started);
            stop.CancelAfter(left > TimeSpan.Zero ? left : TimeSpan.FromMilliseconds(1));
            var translated = await online;
            NoteOutcome(Environment.TickCount64 - started);
            return translated;
        }
    }

    /// <summary>Kullanılmayan yarış kolunun hatası gözlenmemiş görev hatası olarak kalmasın.</summary>
    private static void Observe(Task task) =>
        task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    public Task<IReadOnlyList<string>> TranslateAllAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default) =>
        Resting && fallback is not null ? fallback.TranslateAllAsync(texts, cancellationToken) : inner.TranslateAllAsync(texts, cancellationToken);

    /// <summary>Başarı süresi ya da (değişince bir kez) yerel modele düşme sebebi panel günlüğüne.</summary>
    private void NoteOutcome(long ms)
    {
        var error = inner.LastError;
        if (error is null && !inner.LastLineWasRateLimited) Log.Write("çeviri", $"Gemini {ms} ms");
        else if (error is not null && error != lastLogged && error != OnlineKeyState.QuotaExceeded)
            Log.Write("çeviri", $"Gemini kullanılamadı ({error}); yerel model çeviriyor");
        lastLogged = error;
    }

    /// <summary>Paneldeki anahtar denemesi: biçim yanlışsa istek gönderilmez; doğruysa örnek satır çevrilir (tek istek).</summary>
    public static async Task<OnlineKeyCheck> CheckAsync(string key, HttpClient? http = null)
    {
        if (!IsWellFormedKey(key)) return new(OnlineKeyState.Invalid, Reason: OnlineKeyReason.MalformedKey);
        var result = await AiTranslator.TestAsync(AiProvider.Gemini, key, ModelId(), http);
        return new(result.State);
    }

    public void Dispose() => http.Dispose();

    /// <summary>
    /// Gemini'nin 429 yanıtlarını izler: dakikalık sınırda retryDelay (yoksa <see cref="DefaultBackoff"/>), gün kotasında
    /// <see cref="DailyBackoff"/> boyunca bekleme koyar. Yanıt olduğu gibi AiTranslator'a geçer (o satırı yerel modele verir).
    /// </summary>
    private sealed class QuotaWatch(HttpMessageHandler inner, Func<DateTimeOffset> now) : DelegatingHandler(inner)
    {
        private long untilTicks = DateTimeOffset.MinValue.UtcTicks;

        public DateTimeOffset Until => new(Interlocked.Read(ref untilTicks), TimeSpan.Zero);

        /// <summary>Yeni bir bekleme başladı (bitiş, gün kotası mı).</summary>
        public event Action<DateTimeOffset, bool>? Blocked;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.TooManyRequests) return response;

            await response.Content.LoadIntoBufferAsync(cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var daily = AiRequest.IsDailyQuota(response.StatusCode, body);
            var wait = daily ? DailyBackoff
                : AiRequest.RateLimit(response.StatusCode, body, AiProvider.Gemini)?.RetryAfter
                  ?? response.Headers.RetryAfter?.Delta
                  ?? DefaultBackoff;
            if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
            var until = now() + wait;
            if (until > Until)
            {
                var wasResting = now() < Until;
                Interlocked.Exchange(ref untilTicks, until.UtcTicks);
                if (!wasResting) Blocked?.Invoke(until, daily);
            }
            return response;
        }
    }
}

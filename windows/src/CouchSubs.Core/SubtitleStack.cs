// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// TV uygulamasındaki altyazı yığınının (tv-webos/app.js: showSubtitle, onClear, showPrevious) aynısı; bilgisayar
/// ekranındaki altyazı penceresi bunu kullanır, böylece ekranda TV'dekiyle aynı satırlar aynı sürelerle görünür.
/// Hızlı konuşmada önceki satır yeni satırın üstünde küçük ve soluk kalır, sonra solarak kalkar; üç kişi art arda
/// konuşursa iki önceki satır da en üstte durur (en çok üç satır). Zaman dışarıdan verilir (saniye); testler saati
/// kendisi ilerletir. Mac'teki SubtitleStack ile aynı kurallar.
///
/// "Geçmiş" (<see cref="History"/>, sohbet geçmişi gibi): son <see cref="HistoryLines"/> satır alt alta kalır, en yenisi en
/// altta tam opak; yeni satır gelince en yeni satır kimliğini koruyarak geçmişe geçer (görünüm onu yukarı kaydırır), en
/// eskisi düşer. Eskiler kademeli solar (%100 → %55, <see cref="HistoryOpacity"/>). "Temizle" geçmişi kaldırmaz;
/// <see cref="HistoryFade"/> sn yeni satır gelmezse hepsi birlikte solarak kalkar (0 = hiç solmaz). Görev paneli gibi satır
/// satır yazılar geçmişe girmez, görünürken geçmiş gizli kalır. Aynı kurallar: TV (tv-webos/app.js showHistory), Mac/iPhone
/// SubtitleStack, Android SubtitleStack.
/// </summary>
public sealed class SubtitleStack
{
    /// <summary>Yeni satır öncekinden bu süre içinde gelirse önceki üstte kalır.</summary>
    public const double StackWithin = 1.5;
    /// <summary>Üstteki satırın tam görünür kaldığı süre; sonra solmaya başlar.</summary>
    public const double PreviousHold = 1.5;
    public const double PreviousFade = 0.4;
    /// <summary>Yeni satırla yer değiştirmedikçe hiçbir satır bundan kısa görünmez.</summary>
    public const double MinVisible = 1.2;
    /// <summary>"Temizle" olayı satırı okuma süresinden erken kaldırmaz; bu sürenin üst sınırı.</summary>
    public const double HoldMax = 5;

    /// <summary>"Geçmiş" tamamen solarak kalkarken geçen süre.</summary>
    public const double HistoryFadeOut = 1;
    /// <summary>Geçmişin en eski satırının opaklığı (en yeni satır 1).</summary>
    public const double HistoryMinOpacity = 0.55;

    /// <summary>Current: en yeni satır; Previous: hemen önceki satır (üstte, soluk); Older: iki önceki satır (en üstte);
    /// History: "Geçmiş"te en yeni satırın üstünde duran eski satır (<see cref="Line.Dim"/> kadar opak).</summary>
    public enum Role { Current, Previous, Older, History }

    /// <param name="Paragraphs">Başlık ve maddeli yazılar (görev paneli gibi) satır satır, sola yaslı gösterilir.</param>
    /// <param name="Fading">Üstteki satır solarak kalkıyor ("Geçmiş"te: bütün geçmiş solarak kalkıyor).</param>
    /// <param name="Dim">"Geçmiş"te satırın opaklığı (en yeni 1, en eski 0,55; <see cref="HistoryOpacity"/>); öbür rollerde 1.</param>
    public sealed record Line(int Id, string Text, Role Role, bool Paragraphs, bool Fading, double Dim = 1)
    {
        /// <summary>Görünümde kullanılacak metin ve yazı boyu çarpanı: uzun çeviri en çok 3 satıra dengeli bölünür
        /// (bkz. <see cref="SubtitleWrap"/>). Görev paneli gibi satır satır yazılar olduğu gibi kalır.</summary>
        public SubtitleWrap.Result Wrapped => Paragraphs ? new SubtitleWrap.Result(Text, 1) : SubtitleWrap.Fit(Text);
    }

    private sealed record Current(int Id, string Text, bool Paragraphs, double ShownAt, double HideAt, double HoldUntil);

    private sealed record Slot(int Id, string Text, double ShownAt)
    {
        public double FadeAt => ShownAt + PreviousHold;
        public double HideAt => FadeAt + PreviousFade;
    }

    /// <summary>Kapalıysa önceki satır üste çıkmaz, yeni satır eskisinin yerine geçer (ayarlardaki seçenek).</summary>
    public bool StackPrevious { get; set; } = true;

    private bool history;
    /// <summary>"Geçmiş" açık mı (Ayarlar › Altyazı › Önceki Satırlar › Geçmiş). Kapanınca geçmiş hemen silinir.</summary>
    public bool History
    {
        get => history;
        set
        {
            history = value;
            if (!value) past.Clear();
        }
    }

    private int historyLines = SubtitleStyle.DefaultHistoryLines;
    /// <summary>Geçmişte ekranda kalan en çok satır (en yeni dahil), 3–8.</summary>
    public int HistoryLines
    {
        get => historyLines;
        set
        {
            historyLines = SubtitleStyle.ClampedHistoryLines(value);
            TrimPast();
        }
    }

    /// <summary>Yeni satır gelmezse geçmişin solmaya başladığı süre (sn); 0 = hiç solmaz. Yeni değer bir sonraki satırla geçerli olur.</summary>
    public double HistoryFade { get; set; } = SubtitleStyle.DefaultHistoryFade;

    private Current? current;
    private Slot? previous;
    private Slot? older;
    /// <summary>"Geçmiş"teki eski satırlar, eskiden yeniye (en yeni satır <see cref="current"/>).</summary>
    private readonly List<Slot> past = [];
    private int lastId;

    /// <summary>Ayarlardaki görünümden üç geçmiş ayarını birden alır.</summary>
    public void Configure(SubtitleStyle style)
    {
        StackPrevious = style.StackPrevious;
        History = style.History;
        HistoryLines = style.HistoryLines;
        HistoryFade = style.HistoryFade;
    }

    /// <summary>"Geçmiş"te en yeni satırdan <paramref name="age"/> sıra yukarıdaki satırın opaklığı: en yeni 1,
    /// <c>lines - 1</c> sıra yukarıdaki (en eski) 0,55; arası eşit adımlarla (5 satırda 1 · 0,89 · 0,78 · 0,66 · 0,55).</summary>
    public static double HistoryOpacity(int age, int lines)
    {
        var steps = Math.Max(1, SubtitleStyle.ClampedHistoryLines(lines) - 1);
        var clamped = Math.Min(Math.Max(0, age), steps);
        return 1 - (1 - HistoryMinOpacity) * clamped / steps;
    }

    /// <summary>Ekranda hiçbir satır yok.</summary>
    public bool IsEmpty(double now) => Lines(now).Count == 0;

    /// <summary>Yeni altyazı. <paramref name="durationMs"/>: bilgisayarın bildirdiği süre (0 ya da eksi ise yazının uzunluğundan hesaplanır).</summary>
    /// <param name="replaces">Bilgisayar bu satırı öncekinin uzamış ya da düzelmiş okuması saydı; önceki üste çıkmaz, bunun yerine geçer (üstteki daha eski satırlar kalır).</param>
    public void Show(string text, int durationMs, bool paragraphs, double now, bool replaces = false)
    {
        Prune(now);
        if (History)
        {
            ShowInHistory(text, durationMs, paragraphs, replaces, now);
            return;
        }
        // Önceki satır kısa göründüyse yeni satırın üstünde kalır. Aynı cümlenin başka bir okunuşu ikinci çeviri gibi
        // durmasın diye üste çıkmaz; görev paneli gibi çok satırlı yazılar da üst üste binmez.
        if (replaces && current is not null && !paragraphs)
        {
            // Üstteki satırlar olduğu gibi kalır.
        }
        else if (StackPrevious && current is { } shown && now - shown.ShownAt < StackWithin && !paragraphs && !shown.Paragraphs && !SameLine(shown.Text, text)
                 && !WithinLines(shown.Text, text))
        {
            PushPrevious(shown.Text, now);
        }
        else if (paragraphs || !WithinLines(current?.Text ?? "", text))
        {
            previous = null;
            older = null;
        }
        // Aynı anda konuşan kişiler tek satırda birleşir (her konuşan kendi satırında): üstte kalan önceki satır yeni
        // satırın içinde zaten varsa ikinci kez görünmez (TV: dropRepeated).
        if (previous is { } prev && WithinLines(prev.Text, text)) previous = null;
        if (older is { } old && WithinLines(old.Text, text)) older = null;
        var reading = 2 + text.Length * 0.06;
        var visible = durationMs > 0 ? Math.Max(MinVisible, durationMs / 1000.0) : Math.Min(8, reading);
        current = new Current(NextId(), text, paragraphs, now, now + visible, now + Math.Min(HoldMax, reading));
    }

    /// <summary>Bilgisayardan gelen "temizle": yazı okunacak kadar görünmediyse kalan süre dolunca kalkar.</summary>
    public void Clear(double now)
    {
        Prune(now);
        // "Geçmiş"te oyundaki satırın kalkması çeviriyi kaldırmaz; geçmiş HistoryFade dolunca solar.
        if (History && current is { Paragraphs: false }) return;
        if (current is not { } shown) return;
        if (shown.HoldUntil <= now) Hide();
        else current = shown with { HideAt = shown.HoldUntil };
    }

    /// <summary>Her şeyi hemen kaldırır (çeviri durdu).</summary>
    public void Hide()
    {
        current = null;
        previous = null;
        older = null;
        past.Clear();
    }

    /// <summary><paramref name="now"/> anında görünen satırlar, yukarıdan aşağıya.</summary>
    public IReadOnlyList<Line> Lines(double now)
    {
        if (current is not { } shown || now >= shown.HideAt) return [];
        if (History)
        {
            var fading = now >= shown.HideAt - HistoryFadeOut;
            if (shown.Paragraphs) return [new Line(shown.Id, shown.Text, Role.Current, true, fading)];
            var count = past.Count;
            var lines = past.Select((slot, index) =>
                new Line(slot.Id, slot.Text, Role.History, false, fading, HistoryOpacity(count - index, historyLines))).ToList();
            lines.Add(new Line(shown.Id, shown.Text, Role.Current, false, fading));
            return lines;
        }
        var result = new List<Line>();
        foreach (var (slot, role) in new[] { (older, Role.Older), (previous, Role.Previous) })
        {
            if (slot is null || now >= slot.HideAt) continue;
            result.Add(new Line(slot.Id, slot.Text, role, false, now >= slot.FadeAt));
        }
        result.Add(new Line(shown.Id, shown.Text, Role.Current, shown.Paragraphs, false));
        return result;
    }

    /// <summary>Görünümün değişeceği bir sonraki an (satır solmaya başlar ya da kalkar); değişecek bir şey yoksa null.</summary>
    public double? NextChange(double now)
    {
        if (current is not { } shown || now >= shown.HideAt) return null;
        if (History)
        {
            if (double.IsInfinity(shown.HideAt)) return null;
            var next = new[] { shown.HideAt - HistoryFadeOut, shown.HideAt }.Where(t => t > now).ToList();
            return next.Count == 0 ? null : next.Min();
        }
        var times = new List<double> { shown.HideAt };
        foreach (var slot in new[] { older, previous })
            if (slot is not null) times.AddRange([slot.FadeAt, slot.HideAt]);
        var future = times.Where(t => t > now).ToList();
        return future.Count == 0 ? null : future.Min();
    }

    /// <summary>
    /// "Geçmiş"te yeni satır: en yeni satır kimliğini koruyarak geçmişe geçer (görev paneli gelince de; panel tek başına
    /// görünür, kalkınca her şey kalkar); aynı cümlenin yeni okunuşu (ya da <paramref name="replaces"/>) yerine geçer; geçmişte
    /// zaten olan satır ikinci kez durmaz; en çok <see cref="HistoryLines"/> satır. Süre: okuma süresi ile
    /// <see cref="HistoryFade"/>'den uzunu, sonra 1 sn solma; HistoryFade 0 ise satırlar yeni satır gelene dek kalır.
    /// </summary>
    private void ShowInHistory(string text, int durationMs, bool paragraphs, bool replaces, double now)
    {
        previous = null;
        older = null;
        int? id = null;
        if (current is { Paragraphs: false } shown)
        {
            if (!paragraphs && (replaces || SameLine(shown.Text, text) || WithinLines(shown.Text, text)))
                id = shown.Id; // Aynı cümle: yerinde değişir (kayma yok).
            else
                past.Add(new Slot(shown.Id, shown.Text, shown.ShownAt));
        }
        // Geçmişte zaten duran satır (yeniden okunan cümle, birleşmiş konuşanlar) ikinci kez görünmez.
        if (!paragraphs) past.RemoveAll(slot => SameLine(slot.Text, text) || WithinLines(slot.Text, text));
        TrimPast();
        var reading = 2 + text.Length * 0.06;
        var visible = durationMs > 0 ? Math.Max(MinVisible, durationMs / 1000.0) : Math.Min(8, reading);
        var stay = paragraphs ? visible : HistoryFade > 0 ? Math.Max(visible, HistoryFade) + HistoryFadeOut : double.PositiveInfinity;
        current = new Current(id ?? NextId(), text, paragraphs, now, now + stay, now + Math.Min(HoldMax, reading));
    }

    /// <summary>Geçmiş en çok HistoryLines - 1 eski satır tutar (en yeni satırla birlikte HistoryLines); en eskiler düşer.</summary>
    private void TrimPast()
    {
        var keep = Math.Max(0, historyLines - 1);
        if (past.Count > keep) past.RemoveRange(0, past.Count - keep);
    }

    /// <summary>Önceki satır üste çıkar. Orada hâlâ tam görünen bir satır varsa o da bir üst sıraya (iki önceki) kayar.</summary>
    private void PushPrevious(string text, double now)
    {
        older = previous is { } shown && now < shown.FadeAt && !SameLine(shown.Text, text) ? new Slot(NextId(), shown.Text, now) : null;
        previous = new Slot(NextId(), text, now);
    }

    /// <summary>Süresi dolan satırları atar; son satır kalktıysa üsttekiler de kalkar (TV'deki hideSubtitle gibi).</summary>
    private void Prune(double now)
    {
        if (current is { } shown && now >= shown.HideAt) Hide();
        if (previous is { } p && now >= p.HideAt) previous = null;
        if (older is { } o && now >= o.HideAt) older = null;
    }

    private int NextId() => ++lastId;

    /// <summary>
    /// <paramref name="a"/>'nın her satırı <paramref name="b"/>'nin satırlarından biriyle aynı mı (<see cref="SameLine"/>):
    /// b, a'yı da içeren çok konuşanlı satır (TV: withinLines, Mac/iPhone: SubtitleStack.withinLines).
    /// </summary>
    public static bool WithinLines(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || !b.Contains('\n')) return false;
        var theirs = b.Split('\n');
        return a.Split('\n').All(line => string.IsNullOrWhiteSpace(line) || theirs.Any(other => SameLine(line, other)));
    }

    /// <summary>Büyük-küçük harf ve noktalama dışında aynı mı, ya da biri ötekinin başı/devamı mı ("Kapı" → "Kapı daha fazla…").</summary>
    public static bool SameLine(string a, string b)
    {
        var x = Plain(a);
        var y = Plain(b);
        if (x.Length == 0 || y.Length == 0) return x == y;
        // Boşluklar karşılaştırmaya girmez (OCR boşluğu bazen yutar ya da fazladan koyar). Tek sözcüklük satır ise
        // ancak öteki satırda tam sözcük olarak geçerse aynıdır: "No!" ≠ "Not now!", "Go!" ≠ "Going home.".
        var cx = x.Replace(" ", "", StringComparison.Ordinal);
        var cy = y.Replace(" ", "", StringComparison.Ordinal);
        if (cx == cy) return true;
        if (cx.Contains(cy, StringComparison.Ordinal))
            return y.Contains(' ') || (" " + x + " ").Contains(" " + y + " ", StringComparison.Ordinal);
        if (cy.Contains(cx, StringComparison.Ordinal))
            return x.Contains(' ') || (" " + y + " ").Contains(" " + x + " ", StringComparison.Ordinal);
        return false;
    }

    private const string Punctuation = ".,!?;:…\"'“”‘’«»()[]-–—";

    private static string Plain(string text) =>
        string.Join(' ', text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new string([.. word.Where(c => !Punctuation.Contains(c))]))
            .Where(word => word.Length > 0));
}

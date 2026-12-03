// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core;

namespace CouchSubs.Core.Tests;

/// Bilgisayar ekranındaki pencere TV uygulamasıyla (tv-webos/app.js) aynı satırları aynı sürelerle göstermeli (Mac ile aynı testler).
public class SubtitleStackTests
{
    private static List<string> Texts(SubtitleStack stack, double now) => [.. stack.Lines(now).Select(l => l.Text)];

    /// <summary>Ayar kapalıyken hızlı konuşmada önceki satır üste çıkmaz; yeni satır eskisinin yerine geçer.</summary>
    [Fact]
    public void WithoutStackingNewLineReplacesThePrevious()
    {
        var stack = new SubtitleStack { StackPrevious = false };
        stack.Show("Yere yat!", 4000, false, 0);
        stack.Show("Kapıyı tut!", 4000, false, 0.5);
        Assert.Equal(["Kapıyı tut!"], Texts(stack, 0.6));
    }

    /// <summary>Aynı anda konuşanlar tek satırda birleşince önceki satırlar ikinci kez görünmez (Mac ile aynı).</summary>
    [Fact]
    public void JoinedSpeakersDoNotRepeatPreviousLines()
    {
        var stack = new SubtitleStack();
        stack.Show("Satıcı: Bugün ne alırsın?", 6000, false, 0);
        stack.Show("Şoför: Çek arabayı!", 6000, false, 0.3);
        stack.Show("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!", 6000, false, 0.6, replaces: true);
        Assert.Equal(["Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!"], Texts(stack, 0.7));
        stack.Show("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!\nÇocuk: Bak!", 6000, false, 0.9);
        Assert.Equal(["Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!\nÇocuk: Bak!"], Texts(stack, 1));
        Assert.True(SubtitleStack.WithinLines("Şoför: Çek arabayı!", "Satıcı: Ne?\nŞoför: Çek arabayı!"));
        Assert.False(SubtitleStack.WithinLines("Çocuk: Bak!", "Satıcı: Ne?\nŞoför: Çek arabayı!"));
        Assert.False(SubtitleStack.WithinLines("Kapı", "Kapı"));
    }

    [Fact]
    public void LineStaysForGivenDuration()
    {
        var stack = new SubtitleStack();
        stack.Show("Kapıyı aç.", 4000, false, 0);
        Assert.Equal(["Kapıyı aç."], Texts(stack, 3.9));
        Assert.True(stack.IsEmpty(4));
    }

    [Fact]
    public void VeryShortDurationStillShowsMinimumTime()
    {
        var stack = new SubtitleStack();
        stack.Show("Evet.", 100, false, 0);
        Assert.False(stack.IsEmpty(1.1));
        Assert.True(stack.IsEmpty(1.2));
    }

    [Fact]
    public void MissingDurationComesFromLength()
    {
        var stack = new SubtitleStack();
        stack.Show("Evet.", 0, false, 0);
        // 2 sn + 5 harf × 60 ms
        Assert.False(stack.IsEmpty(2.29));
        Assert.True(stack.IsEmpty(2.31));
    }

    [Fact]
    public void FastSpeechStacksUpToThreeLines()
    {
        var stack = new SubtitleStack();
        stack.Show("Birinci", 8000, false, 0);
        stack.Show("İkinci", 8000, false, 0.5);
        stack.Show("Üçüncü", 8000, false, 1);
        var lines = stack.Lines(1);
        Assert.Equal(["Birinci", "İkinci", "Üçüncü"], lines.Select(l => l.Text));
        Assert.Equal([SubtitleStack.Role.Older, SubtitleStack.Role.Previous, SubtitleStack.Role.Current], lines.Select(l => l.Role));
        // Dördüncü satır en eskiyi düşürür.
        stack.Show("Dördüncü", 8000, false, 1.5);
        Assert.Equal(["İkinci", "Üçüncü", "Dördüncü"], Texts(stack, 1.5));
    }

    [Fact]
    public void SlowSpeechReplacesTheLine()
    {
        var stack = new SubtitleStack();
        stack.Show("Birinci", 8000, false, 0);
        stack.Show("İkinci", 8000, false, 2);
        Assert.Equal(["İkinci"], Texts(stack, 2));
    }

    [Fact]
    public void PreviousLineFadesThenGoes()
    {
        var stack = new SubtitleStack();
        stack.Show("Birinci", 8000, false, 0);
        stack.Show("İkinci", 8000, false, 1);
        Assert.False(stack.Lines(2.4)[0].Fading);
        Assert.True(stack.Lines(2.6)[0].Fading);
        Assert.Equal(["İkinci"], Texts(stack, 2.9));
        Assert.Equal(2.5, stack.NextChange(1));
        Assert.Equal(2.9, stack.NextChange(2.5));
        Assert.Equal(9, stack.NextChange(2.9));
    }

    [Fact]
    public void SameSentenceReadAgainDoesNotStack()
    {
        var stack = new SubtitleStack();
        stack.Show("Kapı", 8000, false, 0);
        stack.Show("Kapı daha fazla açılmıyor.", 8000, false, 0.5);
        Assert.Equal(["Kapı daha fazla açılmıyor."], Texts(stack, 0.5));
    }

    /// Bilgisayar "yerine koy" dediyse (aynı cümlenin uzamış okuması) önceki çeviri üste çıkmaz; Türkçeleri birbirini
    /// içermese de. Üstteki daha eski satır yerinde kalır.
    [Fact]
    public void RevisedLineReplacesInsteadOfStacking()
    {
        var stack = new SubtitleStack();
        stack.Show("Birinci", 8000, false, 0);
        stack.Show("Vaktimiz yok", 8000, false, 0.5);
        stack.Show("Bunun için vaktimiz yok, evlat.", 8000, false, 0.8, replaces: true);
        Assert.Equal(["Birinci", "Bunun için vaktimiz yok, evlat."], Texts(stack, 0.8));
    }

    [Fact]
    public void ParagraphsNeverStack()
    {
        var stack = new SubtitleStack();
        stack.Show("Birinci", 8000, false, 0);
        stack.Show("GÖREV\n• Kapıyı bul", 8000, true, 0.5);
        Assert.Equal(["GÖREV\n• Kapıyı bul"], Texts(stack, 0.5));
        Assert.True(stack.Lines(0.5)[0].Paragraphs);
    }

    /// "Temizle" satırı okunacak kadar görünmeden kaldırmaz.
    [Fact]
    public void ClearWaitsForReadingTime()
    {
        var stack = new SubtitleStack();
        stack.Show("Kapıyı aç.", 15000, false, 0);
        stack.Clear(1);
        // 2 sn + 10 harf × 60 ms = 2,6 sn
        Assert.False(stack.IsEmpty(2.5));
        Assert.True(stack.IsEmpty(2.61));
    }

    [Fact]
    public void ClearAfterReadingTimeHidesAtOnce()
    {
        var stack = new SubtitleStack();
        stack.Show("Birinci", 15000, false, 0);
        stack.Show("İkinci", 15000, false, 1);
        stack.Clear(4);
        Assert.True(stack.IsEmpty(4));
        Assert.Null(stack.NextChange(4));
    }

    [Fact]
    public void HideRemovesEverything()
    {
        var stack = new SubtitleStack();
        stack.Show("Birinci", 8000, false, 0);
        stack.Show("İkinci", 8000, false, 0.5);
        stack.Hide();
        Assert.True(stack.IsEmpty(0.5));
    }

    [Theory]
    [InlineData("No!", "Not now!")]
    [InlineData("Go!", "Going home.")]
    [InlineData("No!", "I know!")]
    public void DistinctShortLinesStackEvenWhenOneIsInsideAnotherWord(string first, string next)
    {
        var stack = new SubtitleStack();
        stack.Show(first, 4000, false, 0);
        stack.Show(next, 4000, false, 0.5);
        Assert.Equal([first, next], Texts(stack, 0.5));
    }

    [Fact]
    public void SameLineIgnoresCaseAndPunctuation()
    {
        Assert.True(SubtitleStack.SameLine("Kapıyı aç!", "kapıyı aç."));
        Assert.True(SubtitleStack.SameLine("Kapı", "Kapı daha fazla…"));
        Assert.False(SubtitleStack.SameLine("Evet", "Hayır"));
        // OCR'ın boşluk farkı ve yazılırken okunan satır (birden çok sözcük) yine aynı satırdır.
        Assert.True(SubtitleStack.SameLine("Kapıyı aç!", "Kapıyıaç"));
        Assert.True(SubtitleStack.SameLine("Kapıyı a", "Kapıyı aç!"));
        Assert.False(SubtitleStack.SameLine("No!", "Not now!"));
    }

    // Geçmiş (sohbet geçmişi gibi; Mac SubtitleStackTests ile aynı testler)

    private static SubtitleStack HistoryStack(int lines = 5, double fade = 20) =>
        new() { History = true, HistoryLines = lines, HistoryFade = fade };

    /// <summary>Yeni satır gelince eskiler yukarı kayar, en yenisi en altta; en çok HistoryLines satır, en eskisi düşer. Satır
    /// geçmişe geçerken kimliğini korur (görünüm onu yerinden yukarı kaydırır).</summary>
    [Fact]
    public void HistoryKeepsLastLinesOldestOnTop()
    {
        var stack = HistoryStack(lines: 3);
        stack.Show("Bir", 2000, false, 0);
        var first = stack.Lines(0)[0].Id;
        stack.Show("İki", 2000, false, 5);
        stack.Show("Üç", 2000, false, 10);
        Assert.Equal(["Bir", "İki", "Üç"], Texts(stack, 10));
        Assert.Equal([SubtitleStack.Role.History, SubtitleStack.Role.History, SubtitleStack.Role.Current], stack.Lines(10).Select(l => l.Role));
        Assert.Equal(first, stack.Lines(10)[0].Id);
        stack.Show("Dört", 2000, false, 12);
        Assert.Equal(["İki", "Üç", "Dört"], Texts(stack, 12));
    }

    /// <summary>Eskiler kademeli solar: en yeni 1, en eski 0,55.</summary>
    [Fact]
    public void HistoryOpacitySteps()
    {
        var stack = HistoryStack(lines: 5);
        string[] texts = ["A satırı", "B satırı", "C satırı", "D satırı", "E satırı"];
        for (var i = 0; i < texts.Length; i++) stack.Show(texts[i], 2000, false, i);
        var dims = stack.Lines(4).Select(l => l.Dim).ToList();
        Assert.Equal(5, dims.Count);
        Assert.Equal(0.55, dims[0], 3);
        Assert.Equal(1, dims[^1], 3);
        Assert.Equal(dims.Order(), dims);
        Assert.Equal(0.8875, SubtitleStack.HistoryOpacity(1, 5), 3);
        Assert.Equal(0.55, SubtitleStack.HistoryOpacity(9, 3), 3);
    }

    /// <summary>"Temizle" geçmişi kaldırmaz; süre dolunca hepsi birlikte solar, sonra kalkar.</summary>
    [Fact]
    public void HistoryIgnoresClearAndFadesAfterQuietTime()
    {
        var stack = HistoryStack(lines: 5, fade: 20);
        stack.Show("Bir", 2000, false, 0);
        stack.Show("İki", 2000, false, 3);
        stack.Clear(6);
        Assert.Equal(["Bir", "İki"], Texts(stack, 10));
        Assert.Equal([false, false], stack.Lines(22.9).Select(l => l.Fading));
        Assert.Equal(23, stack.NextChange(10));
        Assert.Equal([true, true], stack.Lines(23.5).Select(l => l.Fading));
        Assert.True(stack.IsEmpty(24));
    }

    /// <summary>"Hiç solmasın": satırlar yeni satır gelene dek kalır; değişecek an yoktur.</summary>
    [Fact]
    public void HistoryNeverFades()
    {
        var stack = HistoryStack(fade: 0);
        stack.Show("Bir", 2000, false, 0);
        Assert.Equal(["Bir"], Texts(stack, 3600));
        Assert.Null(stack.NextChange(1));
        stack.Hide();
        Assert.True(stack.IsEmpty(1));
    }

    /// <summary>Aynı cümlenin yeni okunuşu (ya da replaces) yerine geçer, kaymaz; geçmişte olan satır ikinci kez durmaz.</summary>
    [Fact]
    public void HistoryDoesNotRepeatTheSameLine()
    {
        var stack = HistoryStack();
        stack.Show("Kapı", 2000, false, 0);
        var id = stack.Lines(0)[0].Id;
        stack.Show("Kapı daha fazla dayanmaz.", 2000, false, 0.5);
        Assert.Equal(["Kapı daha fazla dayanmaz."], Texts(stack, 0.5));
        Assert.Equal(id, stack.Lines(0.5)[0].Id);
        stack.Show("Kaç!", 2000, false, 1);
        stack.Show("Kaçç", 2000, false, 1.2, replaces: true);
        Assert.Equal(["Kapı daha fazla dayanmaz.", "Kaçç"], Texts(stack, 1.2));
        stack.Show("Lucia: Ne?", 2000, false, 2);
        stack.Show("Kapı daha fazla dayanmaz.", 2000, false, 3);
        Assert.Equal(["Kaçç", "Lucia: Ne?", "Kapı daha fazla dayanmaz."], Texts(stack, 3));
    }

    /// <summary>Görev paneli geçmişe girmez, görünürken tek başınadır; sonraki satırda geçmiş yine görünür.</summary>
    [Fact]
    public void HistoryParagraphsShowAlone()
    {
        var stack = HistoryStack();
        stack.Show("Bir", 2000, false, 0);
        stack.Show("GÖREV\nKasayı bul", 4000, true, 1);
        Assert.Equal(["GÖREV\nKasayı bul"], Texts(stack, 1));
        stack.Show("İki", 2000, false, 2);
        Assert.Equal(["Bir", "İki"], Texts(stack, 2));
    }

    /// <summary>Geçmiş kapanınca eski satırlar hemen gider; satır sayısı küçülünce fazlası düşer; ayarlar görünümden alınır.</summary>
    [Fact]
    public void HistorySettingsFromStyle()
    {
        var stack = HistoryStack(lines: 5);
        string[] texts = ["A satırı", "B satırı", "C satırı", "D satırı"];
        for (var i = 0; i < texts.Length; i++) stack.Show(texts[i], 2000, false, i);
        stack.HistoryLines = 3;
        Assert.Equal(["B satırı", "C satırı", "D satırı"], Texts(stack, 3));
        var style = new SubtitleStyle { History = false };
        stack.Configure(style);
        Assert.Equal(["D satırı"], Texts(stack, 3));
        stack.Configure(style with { History = true, HistoryLines = 99, HistoryFade = 0 });
        Assert.Equal(8, stack.HistoryLines);
        Assert.Equal(0, stack.HistoryFade);
    }
}

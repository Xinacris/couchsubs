// SPDX-License-Identifier: AGPL-3.0-only

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CouchSubs.Core;

namespace CouchSubs.App.Views;

/// <summary>
/// Saydam altyazı penceresi (<see cref="SubtitleOverlayWindow"/>) ve yayın penceresinin (<see cref="StreamWindow"/>) altyazı
/// satırları: <see cref="SubtitleStack"/>'in satırlarını alttan yığılı bir panele kutu olarak dizer, kutuları kimlikle saklar
/// (solan satırın animasyonu her çizimde baştan başlamasın).
///
/// "Geçmiş"te (Mac SubtitleLinesView, TV showHistory ile aynı hareket): yeni satır gelince eski satırlar yumuşakça yukarı kayar
/// (önceki yerinden yeni yerine, ~280 ms ease-out), en üstten düşen satır kayarak solar, yeni satır altta solarak belirir;
/// bütün geçmiş süre dolunca 1 sn'de birlikte solar. "Geçiş animasyonları" kapalıysa (ya da Windows animasyonları) kayma
/// yok, yalnız kısa solma.
/// </summary>
internal sealed class SubtitleLinesView(StackPanel panel, Func<SubtitleStack.Line, Border> make)
{
    /// <summary>Geçmişte satırların kayma ve beliriş süresi.</summary>
    public static readonly TimeSpan Slide = TimeSpan.FromMilliseconds(280);

    private static readonly IEasingFunction EaseOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    private static IEasingFunction Freeze(EasingFunctionBase ease)
    {
        ease.Freeze();
        return ease;
    }

    private readonly Dictionary<int, (Border Box, SubtitleStack.Role Role)> boxes = [];
    /// <summary>Geçmişin en üstünden düşüp solarak çıkan satırlar (kimlik → kutu); animasyon bitince kalkar.</summary>
    private readonly Dictionary<int, Border> departing = [];

    /// <summary>Kutular yeniden kurulur (yazı boyu, rengi, zemini ya da pencere boyu değişti).</summary>
    public void Reset()
    {
        boxes.Clear();
        departing.Clear();
    }

    /// <param name="lines">Görünen satırlar, yukarıdan aşağıya (<see cref="SubtitleStack.Lines"/>).</param>
    /// <param name="history">"Geçmiş" açık: satırlar kayarak yer değiştirir.</param>
    public void Show(IReadOnlyList<SubtitleStack.Line> lines, bool history)
    {
        var reduced = Theme.Motion.Reduced;
        // Önceki yerler (panelin altından uzaklık; kayma sürüyorsa o anki yer): yeni yerleşimde kutu oradan kayar.
        var before = history ? Positions() : [];
        var hadLines = boxes.Count > 0;

        foreach (var id in boxes.Keys.Except(lines.Select(l => l.Id)).ToList())
        {
            var gone = boxes[id].Box;
            boxes.Remove(id);
            // Geçmişte en üstten düşen satır solarak çıkar (bütün blok kalkıyorsa ya da hareket azaltılmışsa hemen gider).
            if (history && !reduced && lines.Count > 0 && before.ContainsKey(id) && !departing.ContainsKey(id)) Depart(id, gone);
        }
        if (!history) departing.Clear();

        panel.Children.Clear();
        foreach (var ghost in departing.Values) panel.Children.Add(ghost);
        foreach (var line in lines)
        {
            var fresh = false;
            // Satır geçmişe geçince (en yeni → geçmiş) kutu küçük ve soluk olarak yeniden kurulur; yeri korunur (kayma).
            if (!boxes.TryGetValue(line.Id, out var kept) || kept.Role != line.Role)
            {
                fresh = !boxes.ContainsKey(line.Id);
                kept = (make(line), line.Role);
                boxes[line.Id] = kept;
            }
            var box = kept.Box;
            if (line.Fading && box.Tag is not "fading")
            {
                box.Tag = "fading";
                // Geçmiş bütün olarak 1 sn'de solar; hızlı konuşmanın üst satırı kısa sürede.
                var fade = history ? (reduced ? Theme.Motion.ReducedFade : TimeSpan.FromSeconds(SubtitleStack.HistoryFadeOut))
                                   : TimeSpan.FromSeconds(SubtitleStack.PreviousFade);
                box.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, fade));
            }
            else if (history && fresh && hadLines && box.Tag is not "fading")
            {
                // Yeni satır altta solarak belirir.
                box.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, box.Opacity, reduced ? Theme.Motion.ReducedFade : Slide) { EasingFunction = EaseOut });
            }
            panel.Children.Add(box);
        }

        if (!history || reduced || before.Count == 0) return;
        panel.UpdateLayout();
        var after = Positions();
        foreach (var (id, then) in before)
        {
            if (!after.TryGetValue(id, out var now) || Element(id) is not { } element) continue;
            // Kutu önceki yerinde başlar (yeni yerine göre aşağıda), yeni yerine kayar.
            var shift = now - then;
            if (Math.Abs(shift) < 0.5) continue;
            var move = new TranslateTransform(0, shift);
            element.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(shift, 0, Slide) { EasingFunction = EaseOut });
        }
    }

    /// <summary>Düşen satır: o anki opaklığından solar; bitince panelden kalkar.</summary>
    private void Depart(int id, Border box)
    {
        departing[id] = box;
        box.Tag = "fading";
        var fade = new DoubleAnimation(0, Slide) { EasingFunction = EaseOut };
        fade.Completed += (_, _) =>
        {
            if (departing.TryGetValue(id, out var shown) && ReferenceEquals(shown, box)) departing.Remove(id);
            panel.Children.Remove(box);
        };
        box.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private Border? Element(int id) =>
        boxes.TryGetValue(id, out var kept) ? kept.Box : departing.GetValueOrDefault(id);

    /// <summary>Paneldeki kutuların üst kenarının panelin altından uzaklığı (kayma sürüyorsa o anki görünen yer).</summary>
    private Dictionary<int, double> Positions()
    {
        var result = new Dictionary<int, double>();
        var height = panel.ActualHeight;
        if (height <= 0) return result;
        foreach (var (id, box) in boxes.Select(pair => (pair.Key, pair.Value.Box)).Concat(departing.Select(pair => (pair.Key, pair.Value))))
        {
            if (!ReferenceEquals(VisualTreeHelper.GetParent(box), panel)) continue;
            var top = VisualTreeHelper.GetOffset(box).Y + (box.RenderTransform is TranslateTransform move ? move.Y : 0);
            result[id] = height - top;
        }
        return result;
    }
}

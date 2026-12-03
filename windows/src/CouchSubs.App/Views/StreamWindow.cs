// SPDX-License-Identifier: AGPL-3.0-only

using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

/// <summary>
/// "Yayın penceresi" (Mac: StreamWindow.swift): şeffaflık tanımayan yayın programları (TikTok LIVE Studio, Streamlabs,
/// OBS dışındakiler) için düz renkli zeminde altyazı çizen sıradan bir pencere. Programda "Pencere yakalama" ile eklenir,
/// zemin chroma key ile silinir. Başlığı sabittir ki yakalama listesinde bulunsun. Saydam altyazı penceresinden
/// (<see cref="SubtitleOverlayWindow"/>) ayrıdır; altyazı yalnız TV'de gösterilse de satırlar gelir.
/// </summary>
public sealed class StreamWindow : Window
{
    private static StreamWindow? open;

    private readonly AppController controller;
    private readonly SubtitleStack stack = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherTimer timer = new();
    private readonly StackPanel linesPanel = new() { VerticalAlignment = VerticalAlignment.Bottom };
    /// <summary>Ek alanların (görev, telefon mesajı, bildirim) çevirileri; saydam penceredeki gibi üstte, alanın yanına yaslı.</summary>
    private readonly DesktopRegionsPanel regionsPanel;
    /// <summary>Özgün stilli ekran yazısı çevirileri oyun karesindeki kendi yerlerinde (Mac ScreenTextBlocks).</summary>
    private readonly ScreenTextCanvas screenTextLayer = new();
    private readonly Dictionary<string, (string Text, CouchSubs.Core.TextBox? Box, IReadOnlyList<ScreenTranslation.Item>? Blocks)> regions = [];
    private readonly Border linesHost;
    /// <summary>Düz zemin; telefon katmanı ve altyazı bunun üstünde.</summary>
    private readonly Grid root;
    /// <summary>Görünen satırların kutuları (solma ve "Geçmiş"teki kayma animasyonlarıyla).</summary>
    private readonly SubtitleLinesView lineBoxes;
    private double screenUntil;
    /// <summary>Stilli "Ekranı çevir" kutularının kalkacağı an; yoksa 0 (yeni altyazı onları kaldırmaz, TV'deki gibi).</summary>
    private double screenRegionUntil;

    private double Now => clock.Elapsed.TotalSeconds;

    /// <summary>Yazı boyu TV'deki gibi 1080 satırlık ekrana göredir; pencerenin içerik yüksekliğine ölçeklenir.</summary>
    private double Scale => Math.Max(0.2, (linesHost.ActualHeight > 0 ? linesHost.ActualHeight : 720) / 1080);

    /// <summary>Pencereyi açar; zaten açıksa öne getirir.</summary>
    public static void Open(AppController controller)
    {
        if (open is { } window)
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            return;
        }
        open = new StreamWindow(controller);
        open.Show();
    }

    public static bool IsOpen => open is not null;

    /// <summary>Açık pencereyi kapatır (Ayarlar'daki "Akış penceresini kapat"; Mac ile aynı).</summary>
    public static void CloseIfOpen() => open?.Close();

    /// <summary>Yayın programının pencere listesinde görünen ad; altyazıya göre değişmez (Türkçede "CouchSubs Yayın").</summary>
    public static string WindowTitle => Localizer.Current["CouchSubs Stream"];

    private StreamWindow(AppController controller)
    {
        this.controller = controller;
        Title = WindowTitle;
        // 1280x720 içerik: 16:9, yayın programında kaynak oranı bozulmaz.
        SizeToContent = SizeToContent.Manual;
        Width = 1296;
        Height = 759;
        MinWidth = 400;
        MinHeight = 260;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        // Video kaynağında renkli alt piksel yumuşatma kenarda renk saçağı bırakır; gri tonlu yumuşatma keskin kalır.
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        var layers = new Grid();
        // Pencere 16:9 oyun karesinin kendisi: telefon mesajları kendi balonlarının yerinde, altyazının altında (Mac
        // StreamWindow GamePhoneBlocks ile aynı); kenar payı yok.
        lineBoxes = new SubtitleLinesView(linesPanel, MakeBox);
        var phoneLayer = new PhoneBlocksCanvas();
        regionsPanel = new DesktopRegionsPanel(linesPanel, phoneLayer: phoneLayer);
        layers.Children.Add(regionsPanel);
        layers.Children.Add(linesPanel);
        linesHost = new Border { Child = layers };
        root = new Grid { Children = { phoneLayer, screenTextLayer, linesHost } };
        root.Children.Add(BuildBar());
        Content = root;
        // Çubuk yalnız fare pencerenin üstündeyken görünür: yayın programı yakalarken görüntüye girmez.
        MouseEnter += (_, _) => ShowBar();
        MouseLeave += (_, _) => ShowBar();
        ApplyBackground();
        linesHost.SizeChanged += (_, _) =>
        {
            linesHost.Padding = new Thickness(24 * Scale, 0, 24 * Scale, linesHost.ActualHeight * 0.07);
            regionsPanel.Margin = new Thickness(0, 16 * Scale, 0, 0);
            lineBoxes.Reset();
            Refresh();
        };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Refresh();
        };
        controller.StreamEvent += OnEvent;
        controller.StreamHidden += OnHidden;
        controller.PropertyChanged += OnChanged;
        Closed += (_, _) =>
        {
            controller.StreamEvent -= OnEvent;
            controller.StreamHidden -= OnHidden;
            controller.PropertyChanged -= OnChanged;
            timer.Stop();
            open = null;
        };
    }

    // ───── Alt çubuk (tuval 13): Ekranı Çevir, Örtsün, Çubuğu Gizle; gizliyken sağ altta "Çubuğu Göster". ─────

    private Border? bar;
    private Button? showBar;
    private Button? cover;
    private bool barHidden;
    /// <summary>"Örtsün"den önceki zemin koyuluğu (yeniden basınca geri gelir).</summary>
    private int? coverBefore;

    private UIElement BuildBar()
    {
        var text = Localizer.Current;
        Button Pill(string label, Brush background, Brush foreground, FontWeight weight)
        {
            var button = new Button { Content = label, Height = 36, MinHeight = 36, Padding = new Thickness(16, 0, 16, 0), FontSize = 13, FontWeight = weight,
                Background = background, Foreground = foreground, Margin = new Thickness(4, 0, 4, 0) };
            button.SetResourceReference(StyleProperty, "ButtonBase");
            return button;
        }
        var translate = Pill(text["Translate the Screen"], (Brush)FindResource("accentBrush"), (Brush)FindResource("onAccentBrush"), FontWeights.SemiBold);
        translate.Click += async (_, _) =>
        {
            try { await controller.TranslateScreenAsync(); }
            catch (Exception error) { StartupGuard.Log("Yayın penceresinden ekran çevrilemedi", error); }
        };
        cover = Pill(text["Cover"], Brushes.Transparent, Brushes.White, FontWeights.Medium);
        cover.Click += (_, _) => ToggleCover();
        var hide = Pill(text["Hide the Bar"], new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)), Brushes.White, FontWeights.Medium);
        hide.Click += (_, _) => { barHidden = true; ShowBar(); };
        bar = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { translate, cover, hide } },
            Padding = new Thickness(2, 6, 2, 6), CornerRadius = new CornerRadius(24), Background = new SolidColorBrush(Color.FromArgb(0xB3, 0x10, 0x10, 0x14)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16),
        };
        showBar = Pill(text["Show the Bar"], new SolidColorBrush(Color.FromArgb(0x99, 0x10, 0x10, 0x14)), Brushes.White, FontWeights.Medium);
        showBar.Height = showBar.MinHeight = 32;
        showBar.FontSize = 12;
        showBar.HorizontalAlignment = HorizontalAlignment.Right;
        showBar.VerticalAlignment = VerticalAlignment.Bottom;
        showBar.Margin = new Thickness(16);
        showBar.Click += (_, _) => { barHidden = false; ShowBar(); };
        ShowCover();
        var layer = new Grid { Children = { bar, showBar } };
        ShowBar();
        return layer;
    }

    private void ShowBar()
    {
        if (bar is null || showBar is null) return;
        var hover = IsMouseOver;
        bar.Visibility = hover && !barHidden ? Visibility.Visible : Visibility.Collapsed;
        showBar.Visibility = hover && barHidden ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"Örtsün": altyazı zemini tam koyu olur, oyunun İngilizce altyazısı görünmez; yeniden basınca eski koyuluk.</summary>
    private void ToggleCover()
    {
        var style = controller.Settings.Style;
        if (coverBefore is { } before)
        {
            controller.Settings = controller.Settings with { Style = style with { Background = before } };
            coverBefore = null;
        }
        else
        {
            coverBefore = style.Background;
            controller.Settings = controller.Settings with { Style = style with { Background = 100 } };
        }
        ShowCover();
    }

    private void ShowCover()
    {
        if (cover is null) return;
        cover.Background = coverBefore is null ? new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)) : (Brush)FindResource("successBrush");
    }

    private void ApplyBackground()
    {
        var (red, green, blue) = controller.StreamBackground.Rgb();
        root.Background = new SolidColorBrush(Color.FromRgb(red, green, blue));
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppController.StreamBackground)) ApplyBackground();
        if (e.PropertyName != nameof(AppController.Settings)) return;
        // Yazı boyu, rengi ya da zemini değişmiş olabilir; kutular yeniden kurulur.
        lineBoxes.Reset();
        stack.Configure(controller.Settings.Style);
        Refresh();
    }

    /// <summary>Saydam penceredekiyle aynı kurallar (bkz. <see cref="SubtitleOverlayWindow"/>).</summary>
    private void OnEvent(SubtitleEvent e)
    {
        // Önceki satırlar: hızlı konuşmada / Geçmiş (satır sayısı, solma süresi).
        stack.Configure(controller.Settings.Style);
        switch (e.Kind)
        {
            case SubtitleEventKind.Subtitle:
                screenUntil = 0;
                stack.Show(e.Text, e.DurationMs, e.Paragraphs, Now, e.Replaces);
                break;
            case SubtitleEventKind.Screen:
                // Özgün stiliyle gelen çeviriler ekran yazısı gibi stilli kutularda (telefon kartı balonlarıyla);
                // "Ekran yazılarını altyazıdan ayır" kapalıysa eskisi gibi satır satır.
                if (ScreenRegions.Styled(e, controller.Settings.SetTextApart) is { } styled)
                {
                    regions[ScreenRegions.Id] = styled;
                    screenRegionUntil = Now + e.DurationMs / 1000.0;
                    break;
                }
                stack.Show(e.Text, e.DurationMs, paragraphs: true, Now);
                screenUntil = Now + e.DurationMs / 1000.0;
                break;
            case SubtitleEventKind.ScreenClear:
                if (screenUntil > Now) stack.Hide();
                screenUntil = 0;
                regions.Remove(ScreenRegions.Id);
                screenRegionUntil = 0;
                break;
            // Ek alan olayı altyazıya dokunmaz: önceden "temizle" sayılıp yayındaki altyazıyı siliyordu ve çeviri hiç
            // görünmüyordu.
            case SubtitleEventKind.Region:
                if (e.Id is null) break;
                regions.Remove(e.Id);
                if (e.Text.Length > 0) regions[e.Id] = (e.Text, e.Box, e.Blocks);
                break;
            case SubtitleEventKind.RegionClear:
                regions.Clear();
                break;
            default:
                if (screenUntil <= Now) stack.Clear(Now);
                break;
        }
        Refresh();
    }

    private void OnHidden()
    {
        stack.Hide();
        regions.Clear();
        Refresh();
    }

    private void Refresh()
    {
        var now = Now;
        if (screenRegionUntil > 0 && screenRegionUntil <= now)
        {
            regions.Remove(ScreenRegions.Id);
            screenRegionUntil = 0;
        }
        var lines = stack.Lines(now).ToList();
        // Özgün stilli ekran yazısı (Ekranı çevir ve otomatik ekran yazısı) kendi yerinde çizilir; kalanlar eskisi gibi
        // pencerenin üstünde (Mac StreamWindow ile aynı). "Ekranı çevir" ekrandayken onun altında kalan bloklar çizilmez.
        var shown = ScreenRegions.Visible(regions).ToList();
        var inPlace = ScreenTranslation.Layered(shown.Where(pair => pair.Key != "game-phone")
                                                     .SelectMany(pair => pair.Value.Blocks ?? []).Where(ScreenTextCanvas.Draws));
        var listed = new Dictionary<string, (string Text, CouchSubs.Core.TextBox? Box, IReadOnlyList<ScreenTranslation.Item>? Blocks)>();
        foreach (var (id, region) in shown)
        {
            if (id == "game-phone" || region.Blocks is not { Count: > 0 } blocks) { listed[id] = region; continue; }
            var rest = blocks.Where(block => !ScreenTextCanvas.Draws(block)).ToList();
            if (rest.Count > 0) listed[id] = (region.Text, region.Box, rest);
        }
        regionsPanel.ShowRegions(listed, MakeRegionBox);
        lineBoxes.Show(lines, stack.History);
        linesPanel.UpdateLayout();
        Rect? subtitles = linesPanel.Children.Count > 0 && linesPanel.ActualHeight > 0
            ? linesPanel.TransformToAncestor(root).TransformBounds(new Rect(linesPanel.RenderSize))
            : null;
        screenTextLayer.Show(inPlace, subtitles, controller.Settings.Style.Corners == SubtitleCorners.Square);
        timer.Stop();
        if (ScreenRegions.NextChange(stack.NextChange(now), screenRegionUntil) is { } next)
        {
            timer.Interval = TimeSpan.FromSeconds(Math.Max(0.01, next - now));
            timer.Start();
        }
    }

    /// <summary>
    /// TV'deki altyazı kutusu; düz zeminde yarı saydamlık zeminle karışıp chroma key'i bozacağından kutu tam koyudur
    /// (ya da hiç yoktur) ve üst satırlar yazı renginden soldurulur.
    /// </summary>
    private Border MakeBox(SubtitleStack.Line line)
    {
        var style = controller.Settings.Style;
        var scale = Scale;
        var current = line.Role == SubtitleStack.Role.Current;
        var wrapped = line.Wrapped;
        var size = Math.Max(1, OverlayPlacement.FontSize(style.FontSize) * scale * (current ? 1 : 0.8) * wrapped.Scale);
        var boxed = StreamBackgrounds.BoxOpacity(style.Background) > 0;
        // "Geçmiş"te eski satırlar kademeli solar (en yeni 1, en eski 0,55; SubtitleStack.HistoryOpacity).
        var dim = line.Role switch
        {
            SubtitleStack.Role.Current => 1.0, SubtitleStack.Role.Previous => 0.6, SubtitleStack.Role.History => line.Dim, _ => 0.45,
        };
        var color = SpeakerText.Rgb(style.TextRgb);
        if (boxed) color.A = (byte)Math.Round(dim * 255);
        var text = new TextBlock
        {
            FontSize = size,
            FontWeight = style.Bold ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = new SolidColorBrush(color),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = line.Paragraphs ? TextAlignment.Left : TextAlignment.Center,
            LineHeight = size * 1.3,
            Effect = boxed ? null : new DropShadowEffect { Color = Colors.Black, ShadowDepth = 2 * scale, BlurRadius = 4 * scale, Opacity = 1, Direction = 270 },
        };
        // Konuşana göre renk: "Ad: …" satırı o konuşanın renginde (ayar kapalıysa düz metin).
        SpeakerText.Fill(text, wrapped.Text, line.Text, controller.Settings.SpeakerColors, controller.SpeakerBook, color.A, style.NameOnly, style.NameColorMode == NameColorMode.Line);
        return new Border
        {
            Background = boxed ? new SolidColorBrush(SpeakerText.Rgb(style.BackgroundRgb)) : Brushes.Transparent,
            // Köşeli kutu seçiliyse (#1613) sivri köşeli dikdörtgen.
            CornerRadius = new CornerRadius(style.Corner(10 * scale)),
            Padding = current ? new Thickness(26 * scale, 10 * scale, 26 * scale, 10 * scale) : new Thickness(20 * scale, 6 * scale, 20 * scale, 6 * scale),
            Margin = new Thickness(0, 14 * scale, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = text,
        };
    }

    /// <summary>Ek alanın çevirisi: altyazıdan küçük, tam koyu kutu (düz zeminde chroma key bozulmasın); alanın yanına yaslı.</summary>
    private Border MakeRegionBox(string text, CouchSubs.Core.TextBox? area, IReadOnlyList<ScreenTranslation.Item>? blocks)
    {
        var style = controller.Settings.Style;
        var scale = Scale;
        var size = Math.Max(12, OverlayPlacement.FontSize(style.FontSize) * scale * 0.55);
        // Otomatik bulunan ekran yazısı: çeviri özgün yazının stilinde.
        var apart = controller.Settings.SetTextApart;
        if (apart && StyledRegionBox.Make(blocks, size, scale, style.Corners == SubtitleCorners.Square) is { } styled) return styled;
        // Ayrık gösterim: stili bilinmeyen ek alan kutusu altyazı kutusuna benzemesin, zeminsiz ve koyu gölgeli.
        if (apart && StyledRegionBox.Plain(text, size, scale, area) is { } plain) return plain;
        var middle = area is { } box ? (box.Left + box.Right) / 2 : 0.5;
        return new Border
        {
            Background = Brushes.Black,
            CornerRadius = new CornerRadius(style.Corner(8 * scale)),
            Padding = new Thickness(14 * scale, 6 * scale, 14 * scale, 6 * scale),
            Margin = new Thickness(0, 0, 0, 10 * scale),
            HorizontalAlignment = middle < 0.4 ? HorizontalAlignment.Left : middle > 0.6 ? HorizontalAlignment.Right : HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(SpeakerText.Rgb(style.TextRgb)),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = size * 1.25,
            },
        };
    }
}

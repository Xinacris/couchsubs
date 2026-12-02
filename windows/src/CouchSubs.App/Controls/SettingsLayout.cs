// SPDX-License-Identifier: AGPL-3.0-only

using System.Windows;
using System.Windows.Controls;
using CouchSubs.App.Theme;

namespace CouchSubs.App.Controls;

// Ayarlar'ın geniş düzeni (Mac UI/Yeni/SettingsLayout.swift ile aynı kurallar): menü ve bölüm birlikte pencerede ortalanır,
// bölüm en çok size.settingsColumn genişler. Bölüm genişse ilgili kartlar ikişer yan yana durur ve aynı satırdaki kartlar
// aynı boyda olur; geniş kartın içi iki sütuna ayrılır. Pencere daralınca hepsi kendiliğinden alt alta iner. Tek sütunlu
// düzende pencere büyüyünce sağ taraf boş kalıyordu (#1617'nin devamı).

/// <summary>
/// Kartları ya da "›" satırlarını satırlara dizer (Mac SettingsGrid): bir satırda en çok <see cref="Columns"/> öğe, her öğe en
/// az <see cref="MinItemWidth"/> genişlikte; sığmazsa satırdaki öğe sayısı azalır (en az bir). <c>Full="True"</c> ile işaretli
/// öğe satırın tamamını kaplar, satırda tek kalan öğe de öyle. Aynı satırdaki öğeler satırın en uzunu kadar uzar (öğenin
/// VerticalAlignment'ı Stretch olmalı). Gizli ya da içi boş öğe (kendini gizleyen TvAppCard gibi) yer tutmaz.
/// </summary>
public class SettingsGrid : Panel
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(SettingsGrid),
        new FrameworkPropertyMetadata(2, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(SettingsGrid),
        new FrameworkPropertyMetadata(Palette.Size.GetValueOrDefault("settingsCardMin", 380), FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(string), typeof(SettingsGrid),
        new FrameworkPropertyMetadata("l", FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty FullProperty = DependencyProperty.RegisterAttached("Full", typeof(bool), typeof(SettingsGrid),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>Bir satırdaki en çok öğe.</summary>
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    /// <summary>Bir öğenin en dar hali; satıra sığmayan öğe alt satıra iner.</summary>
    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    /// <summary>tasarim.json › space adı: öğeler ve satırlar arası (kartlar arası l, satırlar arası xs).</summary>
    public string Gap { get => (string)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    public static bool GetFull(DependencyObject element) => (bool)element.GetValue(FullProperty);
    public static void SetFull(DependencyObject element, bool value) => element.SetValue(FullProperty, value);

    private readonly record struct Row(UIElement[] Items, double ItemWidth, double Height);

    private List<Row> Rows(double width, bool measure)
    {
        var gap = Sp.V(Gap);
        var fit = (int)Math.Floor((width + gap) / (MinItemWidth + gap));
        var perRow = Math.Max(1, Math.Min(Columns, fit));
        var rows = new List<Row>();
        var current = new List<UIElement>();
        void Flush()
        {
            if (current.Count == 0) return;
            var itemWidth = Math.Max(0, (width - gap * (current.Count - 1)) / current.Count);
            double height = 0;
            foreach (var item in current)
            {
                if (measure) item.Measure(new Size(itemWidth, double.PositiveInfinity));
                height = Math.Max(height, item.DesiredSize.Height);
            }
            rows.Add(new Row([.. current], itemWidth, height));
            current.Clear();
        }
        foreach (UIElement element in InternalChildren)
        {
            if (element.Visibility == Visibility.Collapsed) continue;
            if (measure) element.Measure(new Size(width, double.PositiveInfinity));
            if (element.DesiredSize.Height <= 0) continue;
            if (GetFull(element))
            {
                Flush();
                current.Add(element);
                Flush();
                continue;
            }
            current.Add(element);
            if (current.Count == perRow) Flush();
        }
        Flush();
        return rows;
    }

    /// <summary>Son ölçümün genişliği; yerleşim başka genişlikte gelirse öğeler o genişlikte yeniden ölçülür.</summary>
    private double measuredWidth = double.NaN;

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? MinItemWidth : available.Width;
        measuredWidth = width;
        var rows = Rows(width, measure: true);
        var gap = Sp.V(Gap);
        var height = rows.Sum(row => row.Height) + gap * Math.Max(0, rows.Count - 1);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var gap = Sp.V(Gap);
        var placed = new HashSet<UIElement>();
        double y = 0;
        foreach (var row in Rows(final.Width, measure: !final.Width.Equals(measuredWidth)))
        {
            for (var i = 0; i < row.Items.Length; i++)
            {
                row.Items[i].Arrange(new Rect(i * (row.ItemWidth + gap), y, row.ItemWidth, row.Height));
                placed.Add(row.Items[i]);
            }
            y += row.Height + gap;
        }
        foreach (UIElement element in InternalChildren)
            if (!placed.Contains(element)) element.Arrange(new Rect());
        return final;
    }
}

/// <summary>
/// Geniş kartın içini iki sütuna ayırır (Mac SettingsSplit): sol sütun genişliğin <see cref="Ratio"/> kadarı. İki sütun da en
/// az size.settingsSplitMin genişlikte kalamıyorsa (yan yana iki kartın içi, dar pencere) sütunlar alt alta durur, araya
/// <see cref="StackGap"/> konur. <see cref="Center"/> ile sütunlar dikeyde ortalanır (başlık solda, denetim sağda). İki öğe alır.
/// </summary>
public class SettingsSplit : Panel
{
    public static readonly DependencyProperty RatioProperty = DependencyProperty.Register(nameof(Ratio), typeof(double), typeof(SettingsSplit),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty CenterProperty = DependencyProperty.Register(nameof(Center), typeof(bool), typeof(SettingsSplit),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty StackGapProperty = DependencyProperty.Register(nameof(StackGap), typeof(string), typeof(SettingsSplit),
        new FrameworkPropertyMetadata("unitGap", FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Ratio { get => (double)GetValue(RatioProperty); set => SetValue(RatioProperty, value); }
    public bool Center { get => (bool)GetValue(CenterProperty); set => SetValue(CenterProperty, value); }
    /// <summary>Alt alta dururken sütunlar arası (tasarim.json › space adı).</summary>
    public string StackGap { get => (string)GetValue(StackGapProperty); set => SetValue(StackGapProperty, value); }

    private static double Gap => Sp.V("l");

    /// <summary>İki sütun yan yana sığıyor mu (testler için de).</summary>
    public static bool SideBySide(double width) => width >= Palette.Size.GetValueOrDefault("settingsSplitMin", 300) * 2 + Gap;

    private (double Left, double Right) Widths(double width)
    {
        var left = Math.Floor((width - Gap) * Ratio);
        return (left, Math.Max(0, width - Gap - left));
    }

    private bool Split(double width) => InternalChildren.Count == 2 && SideBySide(width)
        && InternalChildren[0].Visibility != Visibility.Collapsed && InternalChildren[1].Visibility != Visibility.Collapsed;

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? Palette.Size.GetValueOrDefault("settingsSplitMin", 300) : available.Width;
        if (Split(width))
        {
            var (left, right) = Widths(width);
            InternalChildren[0].Measure(new Size(left, double.PositiveInfinity));
            InternalChildren[1].Measure(new Size(right, double.PositiveInfinity));
            return new Size(width, Math.Max(InternalChildren[0].DesiredSize.Height, InternalChildren[1].DesiredSize.Height));
        }
        var gap = Sp.V(StackGap);
        double height = 0;
        var count = 0;
        foreach (UIElement element in InternalChildren)
        {
            element.Measure(new Size(width, double.PositiveInfinity));
            if (element.Visibility == Visibility.Collapsed || element.DesiredSize.Height <= 0) continue;
            if (count++ > 0) height += gap;
            height += element.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Split(final.Width))
        {
            var (left, right) = Widths(final.Width);
            for (var i = 0; i < 2; i++)
            {
                var element = InternalChildren[i];
                var height = element.DesiredSize.Height;
                var y = Center ? Math.Max(0, (final.Height - height) / 2) : 0;
                element.Arrange(new Rect(i == 0 ? 0 : left + Gap, y, i == 0 ? left : right, Center ? height : final.Height));
            }
            return final;
        }
        var gap = Sp.V(StackGap);
        double offset = 0;
        var count = 0;
        foreach (UIElement element in InternalChildren)
        {
            if (element.Visibility == Visibility.Collapsed || element.DesiredSize.Height <= 0)
            {
                element.Arrange(new Rect());
                continue;
            }
            if (count++ > 0) offset += gap;
            element.Arrange(new Rect(0, offset, final.Width, element.DesiredSize.Height));
            offset += element.DesiredSize.Height;
        }
        return final;
    }
}

/// <summary>
/// Tek denetimli kartın satırı (Mac SettingsCompactRow): başlık ve ne yaptığı solda (genişliğin üçte biri, dikeyde ortalı),
/// denetim sağda; dar bölümde alt alta. Denetim XAML'da tek çocuk olarak verilir. Başlık da açıklama da boşsa sol taraf
/// görünmez ve denetim tek başına tam genişlik durur (ana ekrandaki kısa kart).
/// </summary>
public class SettingsCompactRow : SettingsSplit
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingsCompactRow),
        new PropertyMetadata(null, (d, _) => ((SettingsCompactRow)d).UpdateLabel()));
    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(nameof(Hint), typeof(string), typeof(SettingsCompactRow),
        new PropertyMetadata(null, (d, _) => ((SettingsCompactRow)d).UpdateLabel()));

    private readonly StackPanel label = new() { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly TextBlock title = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap };

    public SettingsCompactRow()
    {
        Ratio = 1.0 / 3;
        Center = true;
        StackGap = "unitTitle";
        title.SetResourceReference(TextBlock.StyleProperty, "CardTitleText");
        hint.SetResourceReference(TextBlock.StyleProperty, "HintText");
        hint.Margin = Sp.T("0", "unitHint", "0", "0");
        label.Children.Add(title);
        label.Children.Add(hint);
        Children.Add(label);
    }

    /// <summary>Kartın başlığı (kart kendi başlığını göstermez).</summary>
    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    /// <summary>Başlığın altında ne yaptığını söyleyen satır.</summary>
    public string? Hint { get => (string?)GetValue(HintProperty); set => SetValue(HintProperty, value); }

    private void UpdateLabel()
    {
        title.Text = Title ?? "";
        title.Visibility = string.IsNullOrEmpty(Title) ? Visibility.Collapsed : Visibility.Visible;
        hint.Text = Hint ?? "";
        hint.Visibility = string.IsNullOrEmpty(Hint) ? Visibility.Collapsed : Visibility.Visible;
        label.Visibility = string.IsNullOrEmpty(Title) && string.IsNullOrEmpty(Hint) ? Visibility.Collapsed : Visibility.Visible;
    }
}

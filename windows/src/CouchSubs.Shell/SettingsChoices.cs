// SPDX-License-Identifier: AGPL-3.0-only
// Sadeleştirilmiş Ayarlar'ın seçimleri (Ayarlar sadeleştirme, 1. adım: model ve göç; ekran değişmez). Mac/iPhone:
// core/Sources/CouchSubsCore/Pipeline/SettingsChoices.swift, Android: core/SettingsChoices.kt; ortak deneme dosyası
// core/Tests/CouchSubsCoreTests/Fixtures/settings-choices.json.
//
// İlke (TranslatesGamePhone / GamePhoneSwitchMerge ile aynı yol): yeni seçimler HESAPLANAN değerlerdir. Eski kayıt
// alanlarından okunur, yine onlara yazılır; hiçbir kayıt anahtarı silinmez ya da yeniden adlandırılmaz, eski sürüme dönüş
// güvenlidir. Eski değerler hiçbir seçeneğe uymuyorsa seçim "Özel"dir (eski ayarınız): seçilemez, okunması değerlere
// dokunmaz. Yardımcılar UserSettings üzerinde with-biçimlidir (kaydın kendisi değişmez, dosyaya yazılmaz).

using CouchSubs.Core;

namespace CouchSubs.Shell;

/// <summary>
/// "Ekran yazıları": Kapalı · Görev ve ipuçları · Hepsi (+ Özel). Yedi eski anahtarın yerini alır: AutoScreenText, dört tür
/// (ScreenTextMission, ScreenTextHelp, ScreenTextMenus, ScreenTextOther) ve GameAreaPresets. Görev ve ipuçlarında yardım
/// türü "Tuş ipuçlarını da çevir" alt anahtarıdır (#1662). Telefon türü (ScreenTextPhone) GTA 6 telefonu seçimine aittir.
/// </summary>
public enum ScreenTextChoice { Off, MissionAndHelp, All, Custom }

/// <summary>
/// "GTA 6 telefonu": Kapalı · Yanda panel · Balonların üstünde. ("Yerinde çiz" yalnız Mac'te; Windows'ta bu ayar yok.)
/// TranslatesGamePhone (= AutoReadGamePhone + ScreenTextPhone) ve PhoneMessagesPanel'in yerini alır.
/// </summary>
public enum GamePhoneChoice { Off, Panel, Bubbles }

/// <summary>"Oyun paketleri": Kapalı · Açık · Yalnız paket (GamePacks, PackOnlySubtitles).</summary>
public enum GamePacksChoice { Off, On, PackOnly }

/// <summary>
/// "Önceki satırlar" (Ayarlar › Altyazı): Kapalı · Hızlı konuşmada · Geçmiş. İki görünüm alanının yerini alır:
/// Style.StackPrevious ve Style.History. Geçmiş'in satır sayısı (HistoryLines) ve solma süresi (HistoryFade) ayrı alanlardır,
/// seçim onlara dokunmaz. Mac/iPhone ve Android PreviousLinesChoice ile aynı.
/// </summary>
public enum PreviousLinesChoice
{
    /// <summary>Yeni satır eskisinin yerine geçer.</summary>
    Off,
    /// <summary>Hızlı konuşmada önceki bir iki satır kısa süre üstte kalır (eski "Hızlı konuşmada önceki satırları üstte göster").</summary>
    Fast,
    /// <summary>Sohbet geçmişi gibi: son satırlar alt alta kalır, yeni satır gelince eskiler yukarı kayar.</summary>
    History,
}

/// <summary>
/// Çeviri hızı: Hızlı (kötü okunan satır beklenmez), Dengeli (önerilen bekleme süreleri), Doğru (cümle tamamlanana dek daha
/// uzun beklenir). Gelişmiş'teki iki bekleme kaydırıcısının (MisreadWaitMs, PartialWaitMs) hazır değerleridir; onlar elle
/// başka değere çekilince hiçbiri seçili değildir ("Özel", null). Mac/iPhone ve Android TranslationPace ile aynı.
/// </summary>
public enum TranslationPace { Fast, Balanced, Accurate }

/// <summary>
/// Sadeleştirilmiş Ayarlar'ın bölümleri (dört platformda aynı ad ve sıra): Çeviri · Altyazı · Okuma · Cihazlar · Uygulama,
/// ayrıca Uygulama › Gelişmiş alt sayfası.
/// </summary>
public enum SettingsGroup { Translation, Subtitles, Reading, Devices, App, Advanced }

public static class SettingsChoices
{
    /// <summary>Ekranda seçilebilen ekran yazısı seçimleri (Özel yalnız gösterilir).</summary>
    public static readonly IReadOnlyList<ScreenTextChoice> SelectableScreenText =
        [ScreenTextChoice.Off, ScreenTextChoice.MissionAndHelp, ScreenTextChoice.All];

    /// <summary>Gezinmede görünen beş ana bölüm (Gelişmiş, Uygulama'nın içinden açılır).</summary>
    public static readonly IReadOnlyList<SettingsGroup> MainGroups =
        [SettingsGroup.Translation, SettingsGroup.Subtitles, SettingsGroup.Reading, SettingsGroup.Devices, SettingsGroup.App];

    /// <summary>
    /// Eski bölüm kimlikleri (Mac SettingsSection adları; Windows NavItem Tag 0–8 aynı sırada) → yeni bölüm. Eski
    /// bağlantılar (ana ekran, uyarı kartları) bununla açılır.
    /// </summary>
    public static readonly IReadOnlyList<(string Id, SettingsGroup Group)> LegacySections =
    [
        ("basics", SettingsGroup.Translation), ("appearance", SettingsGroup.Subtitles), ("advanced", SettingsGroup.Advanced),
        ("area", SettingsGroup.Reading), ("packs", SettingsGroup.Translation), ("dubbing", SettingsGroup.Translation),
        ("outputs", SettingsGroup.Subtitles), ("shortcuts", SettingsGroup.Reading), ("console", SettingsGroup.Devices),
    ];

    /// <summary>Eski bölümün yeni yeri; bilinmeyen kimlikte null. Büyük/küçük harf gözetilmez.</summary>
    public static SettingsGroup? GroupOfLegacySection(string id)
    {
        foreach (var (key, group) in LegacySections)
            if (string.Equals(key, id, StringComparison.OrdinalIgnoreCase)) return group;
        return null;
    }

    /// <summary>Windows'un eski NavItem sırası (Tag 0–8: Temel … Konsol ve Kaynak) → yeni bölüm.</summary>
    public static SettingsGroup? GroupOfLegacyPage(int index) =>
        index >= 0 && index < LegacySections.Count ? LegacySections[index].Group : null;

    /// <summary>
    /// Ekran yazıları seçimi. !auto && !hazır alan → Kapalı; auto && görev && !menü && !diğer → Görev ve ipuçları (yardım
    /// türü "Tuş ipuçlarını da çevir" alt anahtarıdır, açık ya da kapalı; #1662: eski "yalnız görev" ayarı da buraya düşer);
    /// auto && dört tür açık → Hepsi; değilse Özel.
    /// </summary>
    public static ScreenTextChoice ScreenTextChoiceOf(this UserSettings s)
    {
        if (!s.AutoScreenText && !s.GameAreaPresets) return Shell.ScreenTextChoice.Off;
        if (!s.AutoScreenText) return Shell.ScreenTextChoice.Custom;
        if (s.ScreenTextMission && s.ScreenTextHelp && s.ScreenTextMenus && s.ScreenTextOther) return Shell.ScreenTextChoice.All;
        if (s.ScreenTextMission && !s.ScreenTextMenus && !s.ScreenTextOther) return Shell.ScreenTextChoice.MissionAndHelp;
        return Shell.ScreenTextChoice.Custom;
    }

    /// <summary>
    /// Ekran yazıları seçimini yazar; Özel hiçbir şeyi değiştirmez, ScreenTextPhone'a hiçbir zaman dokunulmaz. Görev ve
    /// ipuçlarına geçerken "Tuş ipuçlarını da çevir" (ScreenTextHelp) korunur; yalnız Özel'den geçerken açılır.
    /// </summary>
    public static UserSettings WithScreenTextChoice(this UserSettings s, ScreenTextChoice choice) => choice switch
    {
        Shell.ScreenTextChoice.Off => s with { AutoScreenText = false, GameAreaPresets = false },
        Shell.ScreenTextChoice.MissionAndHelp => s with
        {
            AutoScreenText = true, ScreenTextMission = true,
            ScreenTextHelp = s.ScreenTextHelp || s.ScreenTextChoiceOf() == Shell.ScreenTextChoice.Custom,
            ScreenTextMenus = false, ScreenTextOther = false, GameAreaPresets = true,
        },
        Shell.ScreenTextChoice.All => s with
        {
            AutoScreenText = true, ScreenTextMission = true, ScreenTextHelp = true, ScreenTextMenus = true, ScreenTextOther = true,
            GameAreaPresets = true,
        },
        _ => s,
    };

    /// <summary>
    /// Görev ve ipuçlarının alt anahtarı "Tuş ipuçlarını da çevir" (#1662; varsayılan açık): yardım türü (ScreenTextHelp).
    /// Kapalıyken haritanın tuş çubuğu, sekme adları ve yardım kutuları çevrilmez; görev kartı ve açıklaması çevrilir.
    /// Ekranda yalnız Görev ve ipuçları seçiliyken görünür.
    /// </summary>
    public static bool TranslatesButtonPrompts(this UserSettings s) => s.ScreenTextHelp;

    /// <summary>"Tuş ipuçlarını da çevir"i yazar: yalnız ScreenTextHelp değişir.</summary>
    public static UserSettings WithButtonPrompts(this UserSettings s, bool on) => s with { ScreenTextHelp = on };

    /// <summary>GTA 6 telefonu seçimi: !TranslatesGamePhone → Kapalı; PhoneMessagesPanel → Yanda panel; değilse Balonlar.</summary>
    public static GamePhoneChoice GamePhoneChoiceOf(this UserSettings s) =>
        !s.TranslatesGamePhone ? Shell.GamePhoneChoice.Off : s.PhoneMessagesPanel ? Shell.GamePhoneChoice.Panel : Shell.GamePhoneChoice.Bubbles;

    /// <summary>
    /// GTA 6 telefonu seçimini yazar. Kapalı: yalnız TranslatesGamePhone=false (panel değeri korunur; elle "Ekranı çevir"
    /// onu kullanır). Panel/Balonlar: açık + PhoneMessagesPanel.
    /// </summary>
    public static UserSettings WithGamePhoneChoice(this UserSettings s, GamePhoneChoice choice) => choice switch
    {
        Shell.GamePhoneChoice.Off => s with { TranslatesGamePhone = false },
        _ => s with { TranslatesGamePhone = true, PhoneMessagesPanel = choice == Shell.GamePhoneChoice.Panel },
    };

    /// <summary>Oyun paketleri seçimi: !GamePacks → Kapalı; GamePacks && PackOnly → Yalnız paket; değilse Açık.</summary>
    public static GamePacksChoice GamePacksChoiceOf(this UserSettings s) =>
        !s.GamePacks ? Shell.GamePacksChoice.Off : s.PackOnlySubtitles ? Shell.GamePacksChoice.PackOnly : Shell.GamePacksChoice.On;

    /// <summary>Oyun paketleri seçimini yazar; Kapalı'da PackOnlySubtitles korunur (paketler kapalıyken etkisizdir).</summary>
    public static UserSettings WithGamePacksChoice(this UserSettings s, GamePacksChoice choice) => choice switch
    {
        Shell.GamePacksChoice.Off => s with { GamePacks = false },
        Shell.GamePacksChoice.PackOnly => s with { GamePacks = true, PackOnlySubtitles = true },
        _ => s with { GamePacks = true, PackOnlySubtitles = false },
    };

    /// <summary>Hızın iki bekleme değeri (ms).</summary>
    public static (int Misread, int Partial) Waits(this TranslationPace pace) => pace switch
    {
        Shell.TranslationPace.Fast => (400, 0),
        Shell.TranslationPace.Accurate => (1000, 800),
        _ => (SubtitlePipeline.PackWaitMs, SubtitlePipeline.CleanWaitMs),
    };

    /// <summary>Bekleme değerlerine uyan hız; uymuyorsa null ("Özel").</summary>
    public static TranslationPace? PaceOf(int misreadWaitMs, int partialWaitMs)
    {
        foreach (var pace in Enum.GetValues<TranslationPace>())
            if (pace.Waits() == (misreadWaitMs, partialWaitMs)) return pace;
        return null;
    }

    /// <summary>Ayarlardaki hız; null "Özel".</summary>
    public static TranslationPace? TranslationPaceOf(this UserSettings s) => PaceOf(s.MisreadWaitMs, s.PartialWaitMs);

    /// <summary>Hızı yazar; null ("Özel") hiçbir şeyi değiştirmez.</summary>
    public static UserSettings WithTranslationPace(this UserSettings s, TranslationPace? pace) =>
        pace is { } chosen ? s with { MisreadWaitMs = chosen.Waits().Misread, PartialWaitMs = chosen.Waits().Partial } : s;

    /// <summary>
    /// Karakter adı rengi (Mac, iPhone ve Android ile aynı türetme): konuşan rengi kapalıysa Yazıyla aynı; açıkken kayıtlı
    /// mod (eski kayıttaki "Yazıyla aynı" + açık renk Karaktere göre sayılır).
    /// </summary>
    public static NameColorMode NameColorChoiceOf(this UserSettings s) =>
        !s.SpeakerColors ? NameColorMode.Text : s.Style.NameColorMode == NameColorMode.Text ? NameColorMode.Speaker : s.Style.NameColorMode;

    /// <summary>Karakter adı rengini yazar: mod ve SpeakerColors birlikte (ikinci "Konuşan adını renklendir" gereksizleşir).</summary>
    public static UserSettings WithNameColorChoice(this UserSettings s, NameColorMode mode) =>
        s with { Style = s.Style with { NameColorMode = mode }, SpeakerColors = mode != NameColorMode.Text };

    /// <summary>Önceki satırlar seçimi. Okuma: History → Geçmiş; StackPrevious → Hızlı konuşmada; değilse Kapalı.</summary>
    public static PreviousLinesChoice PreviousLinesChoiceOf(this UserSettings s) =>
        s.Style.History ? PreviousLinesChoice.History : s.Style.StackPrevious ? PreviousLinesChoice.Fast : PreviousLinesChoice.Off;

    /// <summary>
    /// Önceki satırlar seçimini yazar. Geçmiş, History ile birlikte StackPrevious'ı da açar (geçmişi tanımayan eski TV
    /// uygulaması hızlı konuşmada önceki satırları gösterir); Hızlı konuşmada ve Kapalı geçmişi kapatır. Satır sayısı ve
    /// solma süresi korunur.
    /// </summary>
    public static UserSettings WithPreviousLinesChoice(this UserSettings s, PreviousLinesChoice choice) =>
        s with { Style = s.Style with { History = choice == PreviousLinesChoice.History, StackPrevious = choice != PreviousLinesChoice.Off } };

    /// <summary>
    /// Uygulama › Gelişmiş › "Tümünü varsayılana döndür": Gelişmiş'teki ortak teknik ayarlar varsayılana döner (iki bekleme,
    /// daha sık okuma, ekran yazılarını altyazıdan ayır, menülerde yanına yaz). Diğer bütün ayarlar olduğu gibi kalır; alan
    /// listesi dört platformda aynı (Mac/iPhone restoringAdvancedDefaults).
    /// </summary>
    public static UserSettings RestoringAdvancedDefaults(this UserSettings s)
    {
        var defaults = new UserSettings();
        return s with
        {
            MisreadWaitMs = defaults.MisreadWaitMs,
            PartialWaitMs = defaults.PartialWaitMs,
            FastSubtitleDetection = defaults.FastSubtitleDetection,
            SetTextApart = defaults.SetTextApart,
            ScreenTextBeside = defaults.ScreenTextBeside,
        };
    }
}

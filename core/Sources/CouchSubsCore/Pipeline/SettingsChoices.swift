// SPDX-License-Identifier: AGPL-3.0-only
// Sadeleştirilmiş Ayarlar'ın seçimleri (Ayarlar sadeleştirme, 1. adım: model ve göç; ekran değişmez).
//
// İlke (translatesGamePhone / mergingGamePhoneSwitches ile aynı yol): yeni seçimler HESAPLANAN özelliklerdir. Eski kayıt
// alanlarından okunur, yine onlara yazılır; hiçbir kayıt anahtarı silinmez ya da yeniden adlandırılmaz, eski sürüme dönüş
// güvenlidir. Eski değerler hiçbir seçeneğe uymuyorsa seçim "Özel"dir (eski ayarınız): seçilemez, okunması değerlere
// dokunmaz. Kurallar dört platformda aynıdır (Windows: CouchSubs.Shell/SettingsChoices.cs, Android: core/SettingsChoices.kt);
// ortak deneme dosyası core/Tests/CouchSubsCoreTests/Fixtures/settings-choices.json.

import Foundation

/// "Ekran yazıları": Kapalı · Görev ve ipuçları · Tümü (+ Özel). Yedi eski anahtarın yerini alır: `autoScreenText`,
/// dört tür (`screenTextMission`, `screenTextHelp`, `screenTextMenus`, `screenTextOther`) ve `gameAreaPresets`.
/// Telefon türü (`screenTextPhone`) bu seçime ait değildir; GTA 6 telefonu seçimine aittir (`GamePhoneChoice`).
public enum ScreenTextChoice: String, CaseIterable, Sendable {
    case off, missionAndHelp, all
    /// Eski değerler seçeneklerden birine uymuyor (ör. otomatik kapalı + hazır alan açık, yalnız "Diğer" açık).
    case custom

    /// Ekranda seçilebilenler (Özel yalnız gösterilir).
    public static let selectable: [ScreenTextChoice] = [.off, .missionAndHelp, .all]
}

/// "GTA 6 telefonu": Kapalı · Yanda panel · Balonların üstünde · (yalnız Mac) Yerinde çiz. Üç eski ayarın yerini alır:
/// `translatesGamePhone` (= `autoReadGamePhone` + `screenTextPhone`), `phoneMessagesPanel`, `drawScreenInPlace`.
public enum GamePhoneChoice: String, CaseIterable, Sendable {
    case off, panel, bubbles
    /// "Ekranı yerinde Türkçe çiz" (`drawScreenInPlace`); yalnız Mac.
    case inPlace

    /// "Yerinde çiz" bu platformda var mı: yalnız Mac (iPhone aynı çekirdeği kullanır ama bu ayarı okumaz).
    public static var inPlaceAvailable: Bool {
        #if os(macOS)
        true
        #else
        false
        #endif
    }

    /// Ekranda seçilebilenler.
    public static func selectable(inPlaceAvailable: Bool = GamePhoneChoice.inPlaceAvailable) -> [GamePhoneChoice] {
        inPlaceAvailable ? [.off, .panel, .bubbles, .inPlace] : [.off, .panel, .bubbles]
    }
}

/// "Oyun paketleri": Kapalı · Açık · Yalnız paket. İki eski anahtarın yerini alır: `gamePacks`, `packOnlySubtitles`.
public enum GamePacksChoice: String, CaseIterable, Sendable {
    case off, on, packOnly
}

/// "Önceki satırlar" (Ayarlar › Altyazı): Kapalı · Hızlı konuşmada · Geçmiş. İki görünüm alanının yerini alır:
/// `style.stackPrevious` ve `style.history`. Geçmiş'in satır sayısı (`historyLines`) ve solma süresi (`historyFade`) ayrı
/// alanlardır, seçim onlara dokunmaz.
public enum PreviousLinesChoice: String, CaseIterable, Sendable {
    /// Yeni satır eskisinin yerine geçer.
    case off
    /// Hızlı konuşmada önceki bir iki satır kısa süre üstte kalır (eski "Hızlı konuşmada önceki satırları üstte göster").
    case fast
    /// Sohbet geçmişi gibi: son satırlar alt alta kalır, yeni satır gelince eskiler yukarı kayar.
    case history
}

/// Çeviri hızı: Hızlı (kötü okunan satır beklenmez), Dengeli (önerilen bekleme süreleri), Doğru (cümle tamamlanana dek daha
/// uzun beklenir). Gelişmiş'teki iki bekleme kaydırıcısının (`misreadWaitMs`, `partialWaitMs`) hazır değerleridir; onlar
/// elle başka değere çekilince hiçbiri seçili değildir ("Özel", `of` nil döner). Windows: TranslationPace (Shell),
/// Android: TranslationPace (core/SubtitlePalette.kt). Açıklama metinleri arayüzde (mac/CouchSubs/UI/Yeni/SubtitlePalette.swift).
public enum TranslationPace: String, Hashable, CaseIterable, Sendable {
    case fast, balanced, accurate

    public var waits: (misread: Int, partial: Int) {
        switch self {
        case .fast: (400, 0)
        case .balanced: (SubtitlePipeline.packWaitMs, SubtitlePipeline.cleanWaitMs)
        case .accurate: (1000, 800)
        }
    }

    public static func of(misreadWaitMs: Int, partialWaitMs: Int) -> TranslationPace? {
        allCases.first { $0.waits.misread == misreadWaitMs && $0.waits.partial == partialWaitMs }
    }

    public static func of(_ settings: UserSettings) -> TranslationPace? {
        of(misreadWaitMs: settings.misreadWaitMs, partialWaitMs: settings.partialWaitMs)
    }
}

/// Sadeleştirilmiş Ayarlar'ın bölümleri (dört platformda aynı ad ve sıra): Çeviri · Altyazı · Okuma · Cihazlar · Uygulama,
/// ayrıca Uygulama › Gelişmiş alt sayfası. Eski bölümlerden eşleme `of(legacySection:)`.
public enum SettingsGroup: String, CaseIterable, Sendable {
    case translation, subtitles, reading, devices, app
    /// Uygulama › Gelişmiş (teknik ayarlar; en altta "Tümünü varsayılana döndür", `restoringAdvancedDefaults()`).
    case advanced

    /// Gezinmede görünen beş ana bölüm (Gelişmiş, Uygulama'nın içinden açılır).
    public static let main: [SettingsGroup] = [.translation, .subtitles, .reading, .devices, .app]

    /// Eski bölüm kimlikleri (Mac SettingsSection, iPhone PhoneSettingsSection, Android SettingsSection, Windows NavItem
    /// sırası 0–8; küçük harf, Mac adlarıyla) → yeni bölüm. Eski bağlantılar (ana ekran, uyarı kartları) bununla açılır.
    public static let legacySections: [(id: String, group: SettingsGroup)] = [
        ("basics", .translation), ("appearance", .subtitles), ("advanced", .advanced), ("area", .reading),
        ("packs", .translation), ("dubbing", .translation), ("outputs", .subtitles), ("shortcuts", .reading),
        ("console", .devices),
    ]

    /// Eski bölümün yeni yeri; bilinmeyen kimlikte nil. Büyük/küçük harf gözetilmez (Android BASICS).
    public static func of(legacySection id: String) -> SettingsGroup? {
        let key = id.lowercased()
        return legacySections.first { $0.id == key }?.group
    }
}

extension UserSettings {
    /// Ekran yazıları seçimi. Okuma: !auto && !hazır alan → Kapalı; auto && görev && !menü && !diğer → Görev ve ipuçları
    /// (yardım türü "Tuş ipuçlarını da çevir" alt anahtarıdır, açık ya da kapalı; #1662: eski "yalnız görev" ayarı da buraya
    /// düşer); auto && dört tür açık → Tümü; değilse Özel. Yazma Özel'de hiçbir şeyi değiştirmez; `screenTextPhone`'a
    /// hiçbir zaman dokunmaz. Görev ve ipuçlarına geçerken `screenTextHelp` korunur; yalnız Özel'den geçerken açılır.
    public var screenTextChoice: ScreenTextChoice {
        get {
            if !autoScreenText && !gameAreaPresets { return .off }
            guard autoScreenText else { return .custom }
            if screenTextMission && screenTextHelp && screenTextMenus && screenTextOther { return .all }
            if screenTextMission && !screenTextMenus && !screenTextOther { return .missionAndHelp }
            return .custom
        }
        set {
            switch newValue {
            case .off:
                autoScreenText = false
                gameAreaPresets = false
            case .missionAndHelp:
                let fromCustom = screenTextChoice == .custom
                autoScreenText = true
                screenTextMission = true
                screenTextHelp = screenTextHelp || fromCustom
                screenTextMenus = false
                screenTextOther = false
                gameAreaPresets = true
            case .all:
                autoScreenText = true
                screenTextMission = true
                screenTextHelp = true
                screenTextMenus = true
                screenTextOther = true
                gameAreaPresets = true
            case .custom:
                break
            }
        }
    }

    /// Görev ve ipuçlarının alt anahtarı "Tuş ipuçlarını da çevir" (#1662; varsayılan açık): yardım türü
    /// (`screenTextHelp`). Kapalıyken haritanın tuş çubuğu, sekme adları ve yardım kutuları çevrilmez; görev kartı ve
    /// açıklaması çevrilir. Ekranda yalnız Görev ve ipuçları seçiliyken görünür. Yazma yalnız `screenTextHelp`'i değiştirir.
    public var translatesButtonPrompts: Bool {
        get { screenTextHelp }
        set { screenTextHelp = newValue }
    }

    /// GTA 6 telefonu seçimi. Okuma: !translatesGamePhone → Kapalı; (Mac) drawScreenInPlace → Yerinde çiz;
    /// phoneMessagesPanel → Yanda panel; değilse Balonların üstünde.
    public func gamePhoneChoice(inPlaceAvailable: Bool) -> GamePhoneChoice {
        if !translatesGamePhone { return .off }
        if inPlaceAvailable && drawScreenInPlace { return .inPlace }
        return phoneMessagesPanel ? .panel : .bubbles
    }

    /// GTA 6 telefonu seçimini yazar. Kapalı: yalnız translatesGamePhone=false (panel değeri korunur; elle "Ekranı çevir" onu
    /// kullanır). Panel/Balonlar: açık + phoneMessagesPanel (Mac'te yerinde çizim de kapanır, yoksa seçim geri okunmaz).
    /// Yerinde çiz: açık + drawScreenInPlace=true (yerinde çizim olmayan platformda Yanda panel sayılır).
    public mutating func setGamePhoneChoice(_ choice: GamePhoneChoice, inPlaceAvailable: Bool) {
        switch choice {
        case .off:
            translatesGamePhone = false
        case .panel, .bubbles:
            translatesGamePhone = true
            phoneMessagesPanel = choice == .panel
            if inPlaceAvailable { drawScreenInPlace = false }
        case .inPlace:
            translatesGamePhone = true
            if inPlaceAvailable { drawScreenInPlace = true } else { phoneMessagesPanel = true }
        }
    }

    /// Bu platformdaki GTA 6 telefonu seçimi (Mac'te Yerinde çiz dahil).
    public var gamePhoneChoice: GamePhoneChoice {
        get { gamePhoneChoice(inPlaceAvailable: GamePhoneChoice.inPlaceAvailable) }
        set { setGamePhoneChoice(newValue, inPlaceAvailable: GamePhoneChoice.inPlaceAvailable) }
    }

    /// Oyun paketleri seçimi. Okuma: !gamePacks → Kapalı; gamePacks && packOnly → Yalnız paket; değilse Açık. Kapalı yazılınca
    /// packOnlySubtitles korunur (paketler kapalıyken zaten etkisizdir).
    public var gamePacksChoice: GamePacksChoice {
        get { !gamePacks ? .off : packOnlySubtitles ? .packOnly : .on }
        set {
            switch newValue {
            case .off:
                gamePacks = false
            case .on:
                gamePacks = true
                packOnlySubtitles = false
            case .packOnly:
                gamePacks = true
                packOnlySubtitles = true
            }
        }
    }

    /// Önceki satırlar seçimi. Okuma: history → Geçmiş; stackPrevious → Hızlı konuşmada; değilse Kapalı. Yazma: Geçmiş
    /// `history` ile birlikte `stackPrevious`'ı da açar (geçmişi tanımayan eski TV uygulaması hızlı konuşmada önceki satırları
    /// gösterir); Hızlı konuşmada ve Kapalı geçmişi kapatır. Satır sayısı ve solma süresi korunur.
    public var previousLinesChoice: PreviousLinesChoice {
        get { style.history ? .history : style.stackPrevious ? .fast : .off }
        set {
            style.history = newValue == .history
            style.stackPrevious = newValue != .off
        }
    }

    /// Hız seçimi; bekleme değerleri hazır seçimlerden birine uymuyorsa nil ("Özel"). nil yazmak hiçbir şeyi değiştirmez.
    public var translationPace: TranslationPace? {
        get { TranslationPace.of(self) }
        set {
            guard let newValue else { return }
            misreadWaitMs = newValue.waits.misread
            partialWaitMs = newValue.waits.partial
        }
    }

    /// Karakter adı rengi (Yazıyla aynı · Tek renk · Karaktere göre · Tüm satır). Dört platformda aynı türetme: konuşan rengi
    /// kapalıysa Yazıyla aynı; açıkken kayıtlı mod (eski kayıttaki "Yazıyla aynı" + açık renk Karaktere göre sayılır).
    /// Yazma modu ve `speakerColors`'u birlikte yazar (Windows'taki ikinci "Konuşan adını renklendir" anahtarı gereksizleşir).
    public var nameColorChoice: NameColorMode {
        get { !speakerColors ? .text : style.nameColorMode == .text ? .speaker : style.nameColorMode }
        set {
            style.nameColorMode = newValue
            speakerColors = newValue != .text
        }
    }

    /// Uygulama › Gelişmiş › "Tümünü varsayılana döndür": Gelişmiş'teki ortak teknik ayarlar varsayılana döner (iki bekleme,
    /// daha sık okuma, ekran yazılarını altyazıdan ayır, menülerde yanına yaz). Diğer bütün ayarlar olduğu gibi kalır.
    /// Dört platformda aynı alan listesi.
    public func restoringAdvancedDefaults() -> UserSettings {
        let defaults = UserSettings()
        var settings = self
        settings.misreadWaitMs = defaults.misreadWaitMs
        settings.partialWaitMs = defaults.partialWaitMs
        settings.fastSubtitleDetection = defaults.fastSubtitleDetection
        settings.setTextApart = defaults.setTextApart
        settings.screenTextBeside = defaults.screenTextBeside
        return settings
    }
}

// SPDX-License-Identifier: AGPL-3.0-only
// Sadeleştirilmiş Ayarlar'ın seçimleri (Ayarlar sadeleştirme, 1. adım: model ve göç; ekran değişmez). Mac/iPhone:
// core/Sources/CouchSubsCore/Pipeline/SettingsChoices.swift, Windows: CouchSubs.Shell/SettingsChoices.cs; ortak deneme
// dosyası fixtures/settings-choices.json.
//
// İlke (setGamePhone / mergeGamePhoneSwitches ile aynı yol): yeni seçimler HESAPLANAN değerlerdir. Eski kayıt anahtarlarından
// okunur, yine onlara yazılır; hiçbir anahtar silinmez ya da yeniden adlandırılmaz, eski sürüme dönüş güvenlidir. Eski
// değerler hiçbir seçeneğe uymuyorsa seçim "Özel"dir (eski ayarınız): seçilemez, okunması değerlere dokunmaz. Kayda yalnız
// değişen anahtarlar yazılır (ChoiceFields.changes; AppSettings.applyChoiceFields).
package com.couchsubs.mobile.core

/**
 * "Ekran yazıları": Kapalı · Görev ve ipuçları · Tümü (+ Özel). Yedi eski anahtarın yerini alır: autoScreenText, dört tür
 * (screenTextMission, screenTextHelp, screenTextMenus, screenTextOther) ve gameAreaPresets. Telefon türü (screenTextPhone)
 * GTA 6 telefonu seçimine aittir.
 */
enum class ScreenTextChoice {
    OFF, MISSION_AND_HELP, ALL,
    /** Eski değerler seçeneklerden birine uymuyor (ör. otomatik kapalı + hazır alan açık, yalnız "Diğer" açık). */
    CUSTOM;

    companion object {
        /** Ekranda seçilebilenler (Özel yalnız gösterilir). */
        val SELECTABLE = listOf(OFF, MISSION_AND_HELP, ALL)
    }
}

/**
 * "GTA 6 telefonu": Kapalı · Yanda panel · Balonların üstünde ("Yerinde çiz" yalnız Mac'te; telefonlarda bu ayar yok).
 * autoReadGamePhone + screenTextPhone ([ChoiceFields.translatesGamePhone]) ve phoneMessagesPanel'in yerini alır.
 */
enum class GamePhoneChoice { OFF, PANEL, BUBBLES }

/** "Oyun paketleri": Kapalı · Açık · Yalnız paket (packsEnabled, packOnlySubtitles). */
enum class GamePacksChoice { OFF, ON, PACK_ONLY }

/**
 * "Önceki satırlar" (Ayarlar › Altyazı): Kapalı · Hızlı konuşmada · Geçmiş. İki görünüm alanının yerini alır: stackPrevious ve
 * history. Geçmiş'in satır sayısı (historyLines) ve solma süresi (historyFade) ayrı alanlardır, seçim onlara dokunmaz.
 */
enum class PreviousLinesChoice {
    /** Yeni satır eskisinin yerine geçer. */
    OFF,
    /** Hızlı konuşmada önceki bir iki satır kısa süre üstte kalır (eski "Hızlı konuşmada önceki satırları üstte göster"). */
    FAST,
    /** Sohbet geçmişi gibi: son satırlar alt alta kalır, yeni satır gelince eskiler yukarı kayar. */
    HISTORY,
}

/**
 * Sadeleştirilmiş Ayarlar'ın bölümleri (dört platformda aynı ad ve sıra): Çeviri · Altyazı · Okuma · Cihazlar · Uygulama,
 * ayrıca Uygulama › Gelişmiş alt sayfası.
 */
enum class SettingsGroup {
    TRANSLATION, SUBTITLES, READING, DEVICES, APP, ADVANCED;

    companion object {
        /** Gezinmede görünen beş ana bölüm (Gelişmiş, Uygulama'nın içinden açılır). */
        val MAIN = listOf(TRANSLATION, SUBTITLES, READING, DEVICES, APP)

        /** Eski bölüm kimlikleri (Mac SettingsSection adları; Android SettingsSection adları aynı) → yeni bölüm. */
        val LEGACY_SECTIONS: List<Pair<String, SettingsGroup>> = listOf(
            "basics" to TRANSLATION, "appearance" to SUBTITLES, "advanced" to ADVANCED, "area" to READING, "packs" to TRANSLATION,
            "dubbing" to TRANSLATION, "outputs" to SUBTITLES, "shortcuts" to READING, "console" to DEVICES,
        )

        /** Eski bölümün yeni yeri (ör. "BASICS" ya da "basics"); bilinmeyen kimlikte null. */
        fun ofLegacySection(id: String): SettingsGroup? = LEGACY_SECTIONS.firstOrNull { it.first.equals(id, ignoreCase = true) }?.second
    }
}

/**
 * Seçimlerin okuyup yazdığı eski kayıt alanları (AppSettings'teki anahtarlar ve varsayılanları). Alan adları kayıt
 * anahtarlarıdır (Mac/iPhone'daki gamePacks burada packsEnabled).
 */
data class ChoiceFields(
    val autoScreenText: Boolean = false,
    val gameAreaPresets: Boolean = false,
    val screenTextPhone: Boolean = true,
    val screenTextMission: Boolean = true,
    val screenTextHelp: Boolean = true,
    val screenTextMenus: Boolean = false,
    val screenTextOther: Boolean = false,
    val autoReadGamePhone: Boolean = true,
    val phoneMessagesPanel: Boolean = true,
    val packsEnabled: Boolean = true,
    val packOnlySubtitles: Boolean = false,
    val misreadWaitMs: Int = SubtitlePipeline.PACK_WAIT_MS,
    val partialWaitMs: Int = SubtitlePipeline.CLEAN_WAIT_MS,
    val speakerColors: Boolean = true,
    val nameColorMode: NameColorMode = NameColorMode.SPEAKER,
    val fastSubtitleDetection: Boolean = false,
    val setTextApart: Boolean = true,
    val screenTextBeside: Boolean = false,
    val stackPrevious: Boolean = true,
    val history: Boolean = false,
    val historyLines: Int = SubtitleStyle.DEFAULT_HISTORY_LINES,
    val historyFade: Int = SubtitleStyle.DEFAULT_HISTORY_FADE,
) {
    /** GTA 6 telefonu okunur mu (AppSettings.readsGamePhone ile aynı kural). */
    val translatesGamePhone: Boolean get() = autoReadGamePhone || (autoScreenText && screenTextPhone)

    /** Kayıt anahtarı → kayıttaki değer (nameColorMode adıyla saklanır: "SPEAKER"). */
    fun stored(): Map<String, Any> = linkedMapOf(
        "autoScreenText" to autoScreenText, "gameAreaPresets" to gameAreaPresets, "screenTextPhone" to screenTextPhone,
        "screenTextMission" to screenTextMission, "screenTextHelp" to screenTextHelp, "screenTextMenus" to screenTextMenus,
        "screenTextOther" to screenTextOther, "autoReadGamePhone" to autoReadGamePhone, "phoneMessagesPanel" to phoneMessagesPanel,
        "packsEnabled" to packsEnabled, "packOnlySubtitles" to packOnlySubtitles, "misreadWaitMs" to misreadWaitMs,
        "partialWaitMs" to partialWaitMs, "speakerColors" to speakerColors, "nameColorMode" to nameColorMode.name,
        "fastSubtitleDetection" to fastSubtitleDetection, "setTextApart" to setTextApart, "screenTextBeside" to screenTextBeside,
        "stackPrevious" to stackPrevious, "history" to history, "historyLines" to historyLines, "historyFade" to historyFade,
    )

    /** [before]'a göre değişen anahtarlar (kayda yalnız bunlar yazılır; değişmeyen anahtar kayda eklenmez). */
    fun changes(before: ChoiceFields): Map<String, Any> {
        val old = before.stored()
        return stored().filter { (key, value) -> old[key] != value }
    }
}

object SettingsChoices {
    /**
     * Ekran yazıları seçimi: !auto && !hazır alan → Kapalı; auto && görev && !menü && !diğer → Görev ve ipuçları (yardım
     * türü "Tuş ipuçlarını da çevir" alt anahtarıdır, açık ya da kapalı; #1662: eski "yalnız görev" ayarı da buraya düşer);
     * auto && dört tür açık → Tümü; değilse Özel.
     */
    fun screenText(f: ChoiceFields): ScreenTextChoice = when {
        !f.autoScreenText && !f.gameAreaPresets -> ScreenTextChoice.OFF
        !f.autoScreenText -> ScreenTextChoice.CUSTOM
        f.screenTextMission && f.screenTextHelp && f.screenTextMenus && f.screenTextOther -> ScreenTextChoice.ALL
        f.screenTextMission && !f.screenTextMenus && !f.screenTextOther -> ScreenTextChoice.MISSION_AND_HELP
        else -> ScreenTextChoice.CUSTOM
    }

    /**
     * Ekran yazıları seçimini yazar; Özel hiçbir şeyi değiştirmez, screenTextPhone'a hiçbir zaman dokunulmaz. Görev ve
     * ipuçlarına geçerken "Tuş ipuçlarını da çevir" (screenTextHelp) korunur; yalnız Özel'den geçerken açılır.
     */
    fun withScreenText(f: ChoiceFields, choice: ScreenTextChoice): ChoiceFields = when (choice) {
        ScreenTextChoice.OFF -> f.copy(autoScreenText = false, gameAreaPresets = false)
        ScreenTextChoice.MISSION_AND_HELP -> f.copy(autoScreenText = true, screenTextMission = true,
            screenTextHelp = f.screenTextHelp || screenText(f) == ScreenTextChoice.CUSTOM,
            screenTextMenus = false, screenTextOther = false, gameAreaPresets = true)
        ScreenTextChoice.ALL -> f.copy(autoScreenText = true, screenTextMission = true, screenTextHelp = true,
            screenTextMenus = true, screenTextOther = true, gameAreaPresets = true)
        ScreenTextChoice.CUSTOM -> f
    }

    /**
     * Görev ve ipuçlarının alt anahtarı "Tuş ipuçlarını da çevir" (#1662; varsayılan açık): yardım türü (screenTextHelp).
     * Kapalıyken haritanın tuş çubuğu, sekme adları ve yardım kutuları çevrilmez; görev kartı ve açıklaması çevrilir.
     * Ekranda yalnız Görev ve ipuçları seçiliyken görünür.
     */
    fun buttonPrompts(f: ChoiceFields): Boolean = f.screenTextHelp

    /** "Tuş ipuçlarını da çevir"i yazar: yalnız screenTextHelp değişir. */
    fun withButtonPrompts(f: ChoiceFields, on: Boolean): ChoiceFields = f.copy(screenTextHelp = on)

    /** GTA 6 telefonu seçimi: telefon okunmuyorsa Kapalı; phoneMessagesPanel → Yanda panel; değilse Balonların üstünde. */
    fun gamePhone(f: ChoiceFields): GamePhoneChoice = when {
        !f.translatesGamePhone -> GamePhoneChoice.OFF
        f.phoneMessagesPanel -> GamePhoneChoice.PANEL
        else -> GamePhoneChoice.BUBBLES
    }

    /**
     * GTA 6 telefonu seçimini yazar. Kapalı: iki telefon anahtarı kapanır, panel değeri korunur (elle "Ekranı çevir" onu
     * kullanır). Panel/Balonlar: iki anahtar açık + phoneMessagesPanel.
     */
    fun withGamePhone(f: ChoiceFields, choice: GamePhoneChoice): ChoiceFields = when (choice) {
        GamePhoneChoice.OFF -> f.copy(autoReadGamePhone = false, screenTextPhone = false)
        else -> f.copy(autoReadGamePhone = true, screenTextPhone = true, phoneMessagesPanel = choice == GamePhoneChoice.PANEL)
    }

    /** Oyun paketleri seçimi: paketler kapalı → Kapalı; açık ve yalnız paket → Yalnız paket; değilse Açık. */
    fun gamePacks(f: ChoiceFields): GamePacksChoice = when {
        !f.packsEnabled -> GamePacksChoice.OFF
        f.packOnlySubtitles -> GamePacksChoice.PACK_ONLY
        else -> GamePacksChoice.ON
    }

    /** Oyun paketleri seçimini yazar; Kapalı'da packOnlySubtitles korunur (paketler kapalıyken etkisizdir). */
    fun withGamePacks(f: ChoiceFields, choice: GamePacksChoice): ChoiceFields = when (choice) {
        GamePacksChoice.OFF -> f.copy(packsEnabled = false)
        GamePacksChoice.ON -> f.copy(packsEnabled = true, packOnlySubtitles = false)
        GamePacksChoice.PACK_ONLY -> f.copy(packsEnabled = true, packOnlySubtitles = true)
    }

    /** Hız; bekleme değerleri hazır seçimlerden birine uymuyorsa null ("Özel"). */
    fun pace(f: ChoiceFields): TranslationPace? = TranslationPace.of(f.misreadWaitMs, f.partialWaitMs)

    /** Hızı yazar; null ("Özel") hiçbir şeyi değiştirmez. */
    fun withPace(f: ChoiceFields, pace: TranslationPace?): ChoiceFields =
        if (pace == null) f else f.copy(misreadWaitMs = pace.misreadMs, partialWaitMs = pace.partialMs)

    /**
     * Karakter adı rengi (Mac, iPhone ve Windows ile aynı türetme): konuşan rengi kapalıysa Yazıyla aynı; açıkken kayıtlı mod
     * (eski kayıttaki "Yazıyla aynı" + açık renk Karaktere göre sayılır).
     */
    fun nameColor(f: ChoiceFields): NameColorMode = when {
        !f.speakerColors -> NameColorMode.TEXT
        f.nameColorMode == NameColorMode.TEXT -> NameColorMode.SPEAKER
        else -> f.nameColorMode
    }

    /** Karakter adı rengini yazar: mod ve speakerColors birlikte. */
    fun withNameColor(f: ChoiceFields, mode: NameColorMode): ChoiceFields =
        f.copy(nameColorMode = mode, speakerColors = mode != NameColorMode.TEXT)

    /**
     * Önceki satırlar seçimi (Mac/iPhone previousLinesChoice, Windows ile aynı): history → Geçmiş; stackPrevious → Hızlı
     * konuşmada; değilse Kapalı.
     */
    fun previousLines(f: ChoiceFields): PreviousLinesChoice = when {
        f.history -> PreviousLinesChoice.HISTORY
        f.stackPrevious -> PreviousLinesChoice.FAST
        else -> PreviousLinesChoice.OFF
    }

    /**
     * Önceki satırlar seçimini yazar: Geçmiş history ile birlikte stackPrevious'ı da açar (geçmişi tanımayan eski TV
     * uygulaması hızlı konuşmada önceki satırları gösterir); Hızlı konuşmada ve Kapalı geçmişi kapatır. Satır sayısı ve
     * solma süresi korunur.
     */
    fun withPreviousLines(f: ChoiceFields, choice: PreviousLinesChoice): ChoiceFields =
        f.copy(history = choice == PreviousLinesChoice.HISTORY, stackPrevious = choice != PreviousLinesChoice.OFF)

    /**
     * Uygulama › Gelişmiş › "Tümünü varsayılana döndür": Gelişmiş'teki ortak teknik ayarlar varsayılana döner (iki bekleme,
     * daha sık okuma, ekran yazılarını altyazıdan ayır, menülerde yanına yaz); alan listesi dört platformda aynı.
     */
    fun restoringAdvancedDefaults(f: ChoiceFields): ChoiceFields {
        val defaults = ChoiceFields()
        return f.copy(misreadWaitMs = defaults.misreadWaitMs, partialWaitMs = defaults.partialWaitMs,
            fastSubtitleDetection = defaults.fastSubtitleDetection, setTextApart = defaults.setTextApart,
            screenTextBeside = defaults.screenTextBeside)
    }
}

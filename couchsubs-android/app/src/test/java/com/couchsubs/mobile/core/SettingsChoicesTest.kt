// SPDX-License-Identifier: AGPL-3.0-only
package com.couchsubs.mobile.core

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Sadeleştirilmiş Ayarlar'ın seçimleri: eski alanlardan okunur, onlara yazılır; "Özel" okumak ve yazmak kayda dokunmaz;
 * eski kayıt yüklenip seçimler okununca hiçbir anahtar yazılmaz. Ortak deneme dosyası fixtures/settings-choices.json
 * (Mac/iPhone SettingsChoicesTests.swift ve Windows SettingsChoicesTests.cs aynı dosyayı okur). "Yerinde çiz"
 * (drawScreenInPlace) yalnız Mac'te; o vakalar atlanır.
 */
class SettingsChoicesTest {
    private val fixture = JSONObject(Fixtures.text("settings-choices.json"))
    private val groups = listOf("screenText", "buttonPrompts", "gamePhone", "gamePacks", "pace", "nameColor", "previousLines")

    private fun mode(name: String) = NameColorMode.valueOf(name.uppercase())

    private fun set(f: ChoiceFields, name: String, v: Any): ChoiceFields = when (name) {
        "autoScreenText" -> f.copy(autoScreenText = v as Boolean)
        "gameAreaPresets" -> f.copy(gameAreaPresets = v as Boolean)
        "screenTextPhone" -> f.copy(screenTextPhone = v as Boolean)
        "screenTextMission" -> f.copy(screenTextMission = v as Boolean)
        "screenTextHelp" -> f.copy(screenTextHelp = v as Boolean)
        "screenTextMenus" -> f.copy(screenTextMenus = v as Boolean)
        "screenTextOther" -> f.copy(screenTextOther = v as Boolean)
        "autoReadGamePhone" -> f.copy(autoReadGamePhone = v as Boolean)
        "phoneMessagesPanel" -> f.copy(phoneMessagesPanel = v as Boolean)
        "gamePacks" -> f.copy(packsEnabled = v as Boolean)
        "packOnlySubtitles" -> f.copy(packOnlySubtitles = v as Boolean)
        "misreadWaitMs" -> f.copy(misreadWaitMs = v as Int)
        "partialWaitMs" -> f.copy(partialWaitMs = v as Int)
        "speakerColors" -> f.copy(speakerColors = v as Boolean)
        "nameColorMode" -> f.copy(nameColorMode = mode(v as String))
        "fastSubtitleDetection" -> f.copy(fastSubtitleDetection = v as Boolean)
        "setTextApart" -> f.copy(setTextApart = v as Boolean)
        "screenTextBeside" -> f.copy(screenTextBeside = v as Boolean)
        "stackPrevious" -> f.copy(stackPrevious = v as Boolean)
        "history" -> f.copy(history = v as Boolean)
        "historyLines" -> f.copy(historyLines = v as Int)
        "historyFade" -> f.copy(historyFade = v as Int)
        else -> error(name)
    }

    private fun get(f: ChoiceFields, name: String): Any = when (name) {
        "gamePacks" -> f.packsEnabled
        "nameColorMode" -> f.nameColorMode.name.lowercase()
        else -> f.stored()[name] ?: error(name)
    }

    private fun fields(item: JSONObject, key: String): ChoiceFields {
        val values = item.optJSONObject(key) ?: return ChoiceFields()
        return values.keys().asSequence().fold(ChoiceFields()) { f, name -> set(f, name, values.get(name)) }
    }

    /** Yalnız Mac'te koşan vaka: yerinde çizim açık ya da drawScreenInPlace geçiyor. */
    private fun macOnly(item: JSONObject) = item.optBoolean("inPlaceAvailable", false) || item.toString().contains("drawScreenInPlace")

    private fun camel(name: String): String = name.lowercase().split('_').mapIndexed { i, part ->
        if (i == 0) part else part.replaceFirstChar { it.uppercase() }
    }.joinToString("")

    private fun read(group: String, f: ChoiceFields): String = when (group) {
        "screenText" -> camel(SettingsChoices.screenText(f).name)
        "buttonPrompts" -> if (SettingsChoices.buttonPrompts(f)) "on" else "off"
        "gamePhone" -> camel(SettingsChoices.gamePhone(f).name)
        "gamePacks" -> camel(SettingsChoices.gamePacks(f).name)
        "pace" -> SettingsChoices.pace(f)?.name?.lowercase() ?: "custom"
        "previousLines" -> SettingsChoices.previousLines(f).name.lowercase()
        else -> SettingsChoices.nameColor(f).name.lowercase()
    }

    private fun write(group: String, choice: String, f: ChoiceFields): ChoiceFields = when (group) {
        "buttonPrompts" -> SettingsChoices.withButtonPrompts(f, choice == "on")
        "screenText" -> SettingsChoices.withScreenText(f, ScreenTextChoice.entries.first { camel(it.name) == choice })
        "gamePhone" -> SettingsChoices.withGamePhone(f, GamePhoneChoice.entries.first { camel(it.name) == choice })
        "gamePacks" -> SettingsChoices.withGamePacks(f, GamePacksChoice.entries.first { camel(it.name) == choice })
        "pace" -> SettingsChoices.withPace(f, TranslationPace.entries.firstOrNull { it.name.lowercase() == choice })
        "previousLines" -> SettingsChoices.withPreviousLines(f, PreviousLinesChoice.entries.first { it.name.lowercase() == choice })
        else -> SettingsChoices.withNameColor(f, mode(choice))
    }

    private fun cases(group: String, kind: String): List<JSONObject> {
        val list = fixture.getJSONObject(group).getJSONArray(kind)
        return (0 until list.length()).map { list.getJSONObject(it) }.filterNot(::macOnly)
    }

    @Test
    fun readTable() {
        var count = 0
        for (group in groups) for (item in cases(group, "read")) {
            val f = fields(item, "fields")
            assertEquals("$group: ${item.getString("name")}", item.getString("choice"), read(group, f))
            count++
        }
        assertTrue(count > 20)
    }

    @Test
    fun writeTable() {
        for (group in groups) for (item in cases(group, "write")) {
            val label = "$group: ${item.getString("name")}"
            val choice = item.getString("choice")
            val before = fields(item, "from")
            val after = write(group, choice, before)
            val expect = item.getJSONObject("expect")
            for (name in expect.keys()) assertEquals("$label: $name", expect.get(name), get(after, name))
            if (choice == "custom") assertTrue(label, after.changes(before).isEmpty())
            else assertEquals("$label (geri okuma)", choice, read(group, after))
        }
    }

    @Test
    fun everySelectableChoiceReadsBack() {
        for (choice in ScreenTextChoice.SELECTABLE) assertEquals(choice, SettingsChoices.screenText(SettingsChoices.withScreenText(ChoiceFields(), choice)))
        for (start in GamePhoneChoice.entries) for (choice in GamePhoneChoice.entries) {
            val f = SettingsChoices.withGamePhone(SettingsChoices.withGamePhone(ChoiceFields(), start), choice)
            assertEquals(choice, SettingsChoices.gamePhone(f))
        }
        for (choice in GamePacksChoice.entries) assertEquals(choice, SettingsChoices.gamePacks(SettingsChoices.withGamePacks(ChoiceFields(), choice)))
        for (pace in TranslationPace.entries) assertEquals(pace, SettingsChoices.pace(SettingsChoices.withPace(ChoiceFields(), pace)))
        for (mode in NameColorMode.entries) assertEquals(mode, SettingsChoices.nameColor(SettingsChoices.withNameColor(ChoiceFields(), mode)))
        for (start in PreviousLinesChoice.entries) for (choice in PreviousLinesChoice.entries) {
            val f = SettingsChoices.withPreviousLines(SettingsChoices.withPreviousLines(ChoiceFields(), start), choice)
            assertEquals("$start → $choice", choice, SettingsChoices.previousLines(f))
        }
    }

    @Test
    fun sections() {
        val sections = fixture.getJSONObject("sections")
        for (legacy in sections.keys()) {
            assertEquals(legacy, sections.getString(legacy), SettingsGroup.ofLegacySection(legacy)?.name?.lowercase())
            assertEquals(legacy, sections.getString(legacy), SettingsGroup.ofLegacySection(legacy.uppercase())?.name?.lowercase())
        }
        assertEquals(sections.length(), SettingsGroup.LEGACY_SECTIONS.size)
        val main = fixture.getJSONArray("mainSections")
        assertEquals((0 until main.length()).map { main.getString(it) }, SettingsGroup.MAIN.map { it.name.lowercase() })
        assertNull(SettingsGroup.ofLegacySection("nothing"))
    }

    @Test
    fun restoringAdvancedDefaults() {
        val table = fixture.getJSONObject("advancedDefaults")
        val restored = SettingsChoices.restoringAdvancedDefaults(fields(table, "from"))
        val expect = table.getJSONObject("expect")
        for (name in expect.keys()) assertEquals(name, expect.get(name), get(restored, name))
    }

    /**
     * Eski sürümün kaydı: seçimler okunur, "Özel" seçimler yeniden yazılır; kayda hiçbir anahtar yazılmaz (eski sürüme dönüş
     * güvenli). Kaydın kendisi `AppSettings.applyChoiceFields` ile yalnız [ChoiceFields.changes] anahtarlarını yazar.
     */
    @Test
    fun legacyValuesAreLeftUntouched() {
        val table = fixture.getJSONObject("legacyFile")
        val old = fields(table, "fields")
        val choices = table.getJSONObject("choices")
        for (group in choices.keys()) assertEquals(group, choices.getString(group), read(group, old))
        var after = SettingsChoices.withScreenText(old, SettingsChoices.screenText(old))
        after = SettingsChoices.withPace(after, SettingsChoices.pace(after))
        assertTrue(after.changes(old).isEmpty())
        // Bir seçim yalnız kendi anahtarlarını yazar.
        assertEquals(setOf("packOnlySubtitles"), SettingsChoices.withGamePacks(old, GamePacksChoice.ON).changes(old).keys)
        assertEquals(setOf("history", "stackPrevious"),
            SettingsChoices.withPreviousLines(old, PreviousLinesChoice.HISTORY).changes(old).keys)
    }
}

// SPDX-License-Identifier: AGPL-3.0-only
package com.couchsubs.mobile.core

import com.couchsubs.mobile.service.LiveStatus
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Telefon ekranının satır yığını TV uygulamasıyla (tv-webos/app.js) ve Mac/iPhone SubtitleStackTests.swift ile aynı satırları
 * aynı sürelerle göstermeli (vakalar oradakilerin aynısı).
 */
class SubtitleStackTest {
    private fun texts(stack: SubtitleStack, at: Double) = stack.lines(at).map { it.text }

    @Test
    fun lineStaysForGivenDuration() {
        val stack = SubtitleStack()
        stack.show("Kapıyı aç.", 4000, now = 0.0)
        assertEquals(listOf("Kapıyı aç."), texts(stack, 3.9))
        assertTrue(stack.isEmpty(4.0))
    }

    @Test
    fun veryShortDurationStillShowsMinimumTime() {
        val stack = SubtitleStack()
        stack.show("Evet.", 100, now = 0.0)
        assertFalse(stack.isEmpty(1.1))
        assertTrue(stack.isEmpty(1.2))
    }

    @Test
    fun missingDurationComesFromLength() {
        val stack = SubtitleStack()
        stack.show("Evet.", 0, now = 0.0)
        // 2 sn + 5 harf × 60 ms
        assertFalse(stack.isEmpty(2.29))
        assertTrue(stack.isEmpty(2.31))
    }

    /** Aynı anda konuşanlar tek satırda birleşince (her konuşan kendi satırında) önceki satırlar ikinci kez görünmez. */
    @Test
    fun joinedSpeakersDoNotRepeatPreviousLines() {
        val stack = SubtitleStack()
        stack.show("Satıcı: Bugün ne alırsın?", 6000, now = 0.0)
        stack.show("Şoför: Çek arabayı!", 6000, now = 0.3)
        stack.show("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!", 6000, replaces = true, now = 0.6)
        assertEquals(listOf("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!"), texts(stack, 0.7))
        stack.show("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!\nÇocuk: Bak!", 6000, now = 0.9)
        assertEquals(listOf("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!\nÇocuk: Bak!"), texts(stack, 1.0))
        assertTrue(SubtitleStack.withinLines("Şoför: Çek arabayı!", "Satıcı: Ne?\nŞoför: Çek arabayı!"))
        assertFalse(SubtitleStack.withinLines("Çocuk: Bak!", "Satıcı: Ne?\nŞoför: Çek arabayı!"))
        assertFalse(SubtitleStack.withinLines("Kapı", "Kapı"))
    }

    @Test
    fun fastSpeechStacksUpToThreeLines() {
        val stack = SubtitleStack()
        stack.show("Birinci", 8000, now = 0.0)
        stack.show("İkinci", 8000, now = 0.5)
        stack.show("Üçüncü", 8000, now = 1.0)
        val lines = stack.lines(1.0)
        assertEquals(listOf("Birinci", "İkinci", "Üçüncü"), lines.map { it.text })
        assertEquals(listOf(SubtitleStack.Line.Role.OLDER, SubtitleStack.Line.Role.PREVIOUS, SubtitleStack.Line.Role.CURRENT), lines.map { it.role })
        // Dördüncü satır en eskiyi düşürür.
        stack.show("Dördüncü", 8000, now = 1.5)
        assertEquals(listOf("İkinci", "Üçüncü", "Dördüncü"), texts(stack, 1.5))
    }

    /** "Önceki satırlar" Kapalı iken hızlı konuşmada da yeni satır eskisinin yerine geçer. */
    @Test
    fun fastSpeechReplacesTheLineWhenStackingIsOff() {
        val stack = SubtitleStack()
        stack.stackPrevious = false
        stack.show("Birinci", 8000, now = 0.0)
        stack.show("İkinci", 8000, now = 0.5)
        assertEquals(listOf("İkinci"), texts(stack, 0.5))
    }

    @Test
    fun slowSpeechReplacesTheLine() {
        val stack = SubtitleStack()
        stack.show("Birinci", 8000, now = 0.0)
        stack.show("İkinci", 8000, now = 2.0)
        assertEquals(listOf("İkinci"), texts(stack, 2.0))
    }

    @Test
    fun previousLineFadesThenGoes() {
        val stack = SubtitleStack()
        stack.show("Birinci", 8000, now = 0.0)
        stack.show("İkinci", 8000, now = 1.0)
        assertEquals(false, stack.lines(2.4).first().fading)
        assertEquals(true, stack.lines(2.6).first().fading)
        assertEquals(listOf("İkinci"), texts(stack, 2.9))
        assertEquals(2.5, stack.nextChange(1.0)!!, 1e-9)
        assertEquals(2.9, stack.nextChange(2.5)!!, 1e-9)
        assertEquals(9.0, stack.nextChange(2.9)!!, 1e-9)
    }

    @Test
    fun sameSentenceReadAgainDoesNotStack() {
        val stack = SubtitleStack()
        stack.show("Kapı", 8000, now = 0.0)
        stack.show("Kapı daha fazla açılmıyor.", 8000, now = 0.5)
        assertEquals(listOf("Kapı daha fazla açılmıyor."), texts(stack, 0.5))
    }

    /** "Yerine koy" (aynı cümlenin uzamış okuması): önceki çeviri üste çıkmaz; üstteki daha eski satır yerinde kalır. */
    @Test
    fun revisedLineReplacesInsteadOfStacking() {
        val stack = SubtitleStack()
        stack.show("Birinci", 8000, now = 0.0)
        stack.show("Vaktimiz yok", 8000, now = 0.5)
        stack.show("Bunun için vaktimiz yok, evlat.", 8000, replaces = true, now = 0.8)
        assertEquals(listOf("Birinci", "Bunun için vaktimiz yok, evlat."), texts(stack, 0.8))
        assertEquals(listOf(SubtitleStack.Line.Role.PREVIOUS, SubtitleStack.Line.Role.CURRENT), stack.lines(0.8).map { it.role })
    }

    @Test
    fun paragraphsNeverStack() {
        val stack = SubtitleStack()
        stack.show("Birinci", 8000, now = 0.0)
        stack.show("GÖREV\n• Kapıyı bul", 8000, paragraphs = true, now = 0.5)
        assertEquals(listOf("GÖREV\n• Kapıyı bul"), texts(stack, 0.5))
        assertEquals(true, stack.lines(0.5).first().paragraphs)
    }

    /** "Temizle" satırı okunacak kadar görünmeden kaldırmaz. */
    @Test
    fun clearWaitsForReadingTime() {
        val stack = SubtitleStack()
        stack.show("Kapıyı aç.", 15000, now = 0.0)
        stack.clear(1.0)
        // 2 sn + 10 harf × 60 ms = 2,6 sn
        assertFalse(stack.isEmpty(2.5))
        assertTrue(stack.isEmpty(2.61))
    }

    @Test
    fun clearAfterReadingTimeHidesAtOnce() {
        val stack = SubtitleStack()
        stack.show("Birinci", 15000, now = 0.0)
        stack.show("İkinci", 15000, now = 1.0)
        stack.clear(4.0)
        assertTrue(stack.isEmpty(4.0))
        assertNull(stack.nextChange(4.0))
    }

    @Test
    fun hideRemovesEverything() {
        val stack = SubtitleStack()
        stack.show("Birinci", 8000, now = 0.0)
        stack.show("İkinci", 8000, now = 0.5)
        stack.hide()
        assertTrue(stack.isEmpty(0.5))
    }

    @Test
    fun distinctShortSentencesAreStacked() {
        for ((first, next) in listOf("No!" to "Not now!", "Go!" to "Going home.", "No!" to "I know!")) {
            val stack = SubtitleStack()
            stack.show(first, 4000, now = 0.0)
            stack.show(next, 4000, now = 0.5)
            assertEquals(listOf(first, next), texts(stack, 0.5))
        }
    }

    @Test
    fun sameLineIgnoresCaseAndPunctuation() {
        assertTrue(SubtitleStack.sameLine("Kapıyı aç!", "kapıyı aç."))
        assertTrue(SubtitleStack.sameLine("Kapı", "Kapı daha fazla…"))
        assertFalse(SubtitleStack.sameLine("Evet", "Hayır"))
        // OCR'ın boşluk farkı ve yazılırken okunan satır (birden çok sözcük) yine aynı satırdır.
        assertTrue(SubtitleStack.sameLine("Kapıyı aç!", "Kapıyıaç"))
        assertTrue(SubtitleStack.sameLine("Kapıyı a", "Kapıyı aç!"))
        assertFalse(SubtitleStack.sameLine("No!", "Not now!"))
    }

    // Geçmiş (sohbet geçmişi gibi)

    private fun historyStack(lines: Int = 5, fade: Double = 20.0) = SubtitleStack().apply {
        history = true
        historyLines = lines
        historyFade = fade
    }

    /**
     * Yeni satır gelince eskiler yukarı kayar, en yenisi en altta; en çok historyLines satır, en eskisi düşer. Satır geçmişe
     * geçerken kimliğini korur (görünüm onu yerinden yukarı kaydırır).
     */
    @Test
    fun historyKeepsLastLinesOldestOnTop() {
        val stack = historyStack(lines = 3)
        stack.show("Bir", 2000, now = 0.0)
        val first = stack.lines(0.0)[0].id
        stack.show("İki", 2000, now = 5.0)
        stack.show("Üç", 2000, now = 10.0)
        assertEquals(listOf("Bir", "İki", "Üç"), texts(stack, 10.0))
        assertEquals(listOf(SubtitleStack.Line.Role.HISTORY, SubtitleStack.Line.Role.HISTORY, SubtitleStack.Line.Role.CURRENT),
            stack.lines(10.0).map { it.role })
        assertEquals(first, stack.lines(10.0)[0].id)
        stack.show("Dört", 2000, now = 12.0)
        assertEquals(listOf("İki", "Üç", "Dört"), texts(stack, 12.0))
    }

    /** Eskiler kademeli solar: en yeni 1, en eski 0,55. */
    @Test
    fun historyOpacitySteps() {
        val stack = historyStack(lines = 5)
        listOf("A satırı", "B satırı", "C satırı", "D satırı", "E satırı").forEachIndexed { i, text ->
            stack.show(text, 2000, now = i.toDouble())
        }
        val dims = stack.lines(4.0).map { it.dim }
        assertEquals(5, dims.size)
        assertEquals(0.55, dims.first(), 0.001)
        assertEquals(1.0, dims.last(), 0.001)
        assertEquals(dims.sorted(), dims)
        assertEquals(0.8875, SubtitleStack.historyOpacity(age = 1, lines = 5), 0.001)
        assertEquals(0.55, SubtitleStack.historyOpacity(age = 9, lines = 3), 0.001)
    }

    /** "Temizle" geçmişi kaldırmaz; süre dolunca hepsi birlikte solar, sonra kalkar. */
    @Test
    fun historyIgnoresClearAndFadesAfterQuietTime() {
        val stack = historyStack(lines = 5, fade = 20.0)
        stack.show("Bir", 2000, now = 0.0)
        stack.show("İki", 2000, now = 3.0)
        stack.clear(6.0)
        assertEquals(listOf("Bir", "İki"), texts(stack, 10.0))
        assertEquals(listOf(false, false), stack.lines(22.9).map { it.fading })
        assertEquals(23.0, stack.nextChange(10.0)!!, 1e-9)
        assertEquals(listOf(true, true), stack.lines(23.5).map { it.fading })
        assertTrue(stack.isEmpty(24.0))
    }

    /** "Hiç solmasın": satırlar yeni satır gelene dek kalır; değişecek an yoktur. */
    @Test
    fun historyNeverFades() {
        val stack = historyStack(fade = 0.0)
        stack.show("Bir", 2000, now = 0.0)
        assertEquals(listOf("Bir"), texts(stack, 3600.0))
        assertNull(stack.nextChange(1.0))
        stack.hide()
        assertTrue(stack.isEmpty(1.0))
    }

    /** Aynı cümlenin yeni okunuşu (ya da replaces) yerine geçer, kaymaz; geçmişte olan satır ikinci kez durmaz. */
    @Test
    fun historyDoesNotRepeatTheSameLine() {
        val stack = historyStack()
        stack.show("Kapı", 2000, now = 0.0)
        val id = stack.lines(0.0)[0].id
        stack.show("Kapı daha fazla dayanmaz.", 2000, now = 0.5)
        assertEquals(listOf("Kapı daha fazla dayanmaz."), texts(stack, 0.5))
        assertEquals(id, stack.lines(0.5)[0].id)
        stack.show("Kaç!", 2000, now = 1.0)
        stack.show("Kaçç", 2000, replaces = true, now = 1.2)
        assertEquals(listOf("Kapı daha fazla dayanmaz.", "Kaçç"), texts(stack, 1.2))
        stack.show("Lucia: Ne?", 2000, now = 2.0)
        stack.show("Kapı daha fazla dayanmaz.", 2000, now = 3.0)
        assertEquals(listOf("Kaçç", "Lucia: Ne?", "Kapı daha fazla dayanmaz."), texts(stack, 3.0))
    }

    /** Görev paneli geçmişe girmez, görünürken tek başınadır; sonraki satırda geçmiş yine görünür. */
    @Test
    fun historyParagraphsShowAlone() {
        val stack = historyStack()
        stack.show("Bir", 2000, now = 0.0)
        stack.show("GÖREV\nKasayı bul", 4000, paragraphs = true, now = 1.0)
        assertEquals(listOf("GÖREV\nKasayı bul"), texts(stack, 1.0))
        stack.show("İki", 2000, now = 2.0)
        assertEquals(listOf("Bir", "İki"), texts(stack, 2.0))
    }

    /** Geçmiş kapanınca eski satırlar hemen gider; satır sayısı küçülünce fazlası düşer; ayarlar görünümden alınır. */
    @Test
    fun historySettingsFromStyle() {
        val stack = historyStack(lines = 5)
        listOf("A satırı", "B satırı", "C satırı", "D satırı").forEachIndexed { i, text -> stack.show(text, 2000, now = i.toDouble()) }
        stack.historyLines = 3
        assertEquals(listOf("B satırı", "C satırı", "D satırı"), texts(stack, 3.0))
        stack.configure(SubtitleStyle(history = false))
        assertEquals(listOf("D satırı"), texts(stack, 3.0))
        stack.configure(SubtitleStyle(history = true, historyLines = 99, historyFade = 0))
        assertEquals(8, stack.historyLines)
        assertEquals(0.0, stack.historyFade, 0.0)
    }

    /**
     * Telefon ekranı yığını sunucunun olaylarından besler (LiveStatus.phoneEvent): Geçmiş'te "temizle" satırları kaldırmaz,
     * yeni satır eskiyi yukarı iter; eski LiveStatus değişmez (yığın kopyalanır).
     */
    @Test
    fun phoneEventFeedsTheHistory() {
        val style = SubtitleStyle(history = true, historyLines = 3)
        var status = LiveStatus()
        status = status.phoneEvent(SubtitleEvent.Subtitle("Jason: Tamam. Gidelim.", 2000), style, now = 0.0)
        val before = status
        status = status.phoneEvent(SubtitleEvent.Cleared, style, now = 3.0)
        status = status.phoneEvent(SubtitleEvent.Subtitle("Lucia: Yakınımda kal.", 2000), style, now = 4.0)
        assertEquals(listOf("Jason: Tamam. Gidelim.", "Lucia: Yakınımda kal."), status.stack.lines(4.0).map { it.text })
        assertEquals(listOf("Jason: Tamam. Gidelim."), before.stack.lines(4.0).map { it.text })
        assertNotEquals(before, status)
        // Kapalı/Hızlı konuşmada eski alanlar aynen çalışır.
        assertEquals("Lucia: Yakınımda kal.", status.current)
    }
}

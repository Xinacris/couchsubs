// SPDX-License-Identifier: AGPL-3.0-only
package com.couchsubs.mobile.core

/**
 * TV uygulamasındaki altyazı yığınının (tv-webos/app.js: showSubtitle, onClear, showPrevious, showHistory) aynısı; Mac/iPhone
 * `SubtitleStack.swift` ve Windows `SubtitleStack` ile aynı kurallar. Telefon ekranı "Geçmiş" seçiliyken satırları buradan
 * çizer (Kapalı ve Hızlı konuşmada eskisi gibi [com.couchsubs.mobile.service.LiveStatus.current] ve `previous`'tan).
 *
 * Hızlı konuşmada önceki satır yeni satırın üstünde küçük ve soluk kalır, sonra solarak kalkar; üç kişi art arda konuşursa
 * iki önceki satır da en üstte durur (en çok üç satır).
 *
 * "Geçmiş" ([history], sohbet geçmişi gibi): son [historyLines] satır alt alta kalır, en yenisi en altta tam opak; yeni satır
 * gelince en yeni satır kimliğini koruyarak geçmişe geçer (görünüm onu yukarı kaydırır), en eskisi düşer. Eskiler kademeli
 * solar (%100 → %55, [historyOpacity]). "Temizle" geçmişi kaldırmaz; [historyFade] sn yeni satır gelmezse hepsi birlikte
 * solarak kalkar (0 = hiç solmaz). Görev paneli gibi satır satır yazılar geçmişe girmez, görünürken geçmiş gizli kalır.
 *
 * Zaman dışarıdan verilir (saniye); testler saati kendisi ilerletir. Durum [LiveStatus] içinde taşındığı için yazan her
 * çağrıdan önce [copy] alınır (Swift'teki değer türü gibi); eşitlik durumun tamamına bakar.
 */
class SubtitleStack {
    /** Ekrandaki bir satır. */
    data class Line(
        val id: Int,
        val text: String,
        val role: Role,
        /** Başlık ve maddeli yazılar (görev paneli gibi) satır satır, sola yaslı gösterilir. */
        val paragraphs: Boolean = false,
        /** Üstteki satır solarak kalkıyor ("Geçmiş"te: bütün geçmiş solarak kalkıyor). */
        val fading: Boolean = false,
        /** "Geçmiş"te satırın opaklığı (en yeni 1, en eski 0,55; [historyOpacity]); öbür rollerde 1. */
        val dim: Double = 1.0,
    ) {
        enum class Role {
            /** Son gelen satır (en altta, tam boy). */
            CURRENT,
            /** Bir önceki satır (üstünde, küçük ve soluk). */
            PREVIOUS,
            /** İki önceki satır (en üstte, daha soluk). */
            OLDER,
            /** "Geçmiş"te en yeni satırın üstünde duran eski satır ([dim] kadar opak). */
            HISTORY,
        }
    }

    private data class Current(
        val id: Int, val text: String, val paragraphs: Boolean, val shownAt: Double, val hideAt: Double, val holdUntil: Double,
    )

    private data class Slot(val id: Int, val text: String, val shownAt: Double) {
        val fadeAt: Double get() = shownAt + PREVIOUS_HOLD
        val hideAt: Double get() = fadeAt + PREVIOUS_FADE
    }

    /** Kapalıysa önceki satır üste çıkmaz, yeni satır eskisinin yerine geçer (ayarlardaki seçenek). */
    var stackPrevious = true

    /** "Geçmiş" açık mı (Ayarlar › Altyazı › Önceki Satırlar › Geçmiş). Kapanınca geçmiş hemen silinir. */
    var history = false
        set(value) {
            field = value
            if (!value) past = emptyList()
        }

    /** Geçmişte ekranda kalan en çok satır (en yeni dahil), 3–8. */
    var historyLines = SubtitleStyle.DEFAULT_HISTORY_LINES
        set(value) {
            field = SubtitleStyle.clampedHistoryLines(value)
            trimPast()
        }

    /** Yeni satır gelmezse geçmişin solmaya başladığı süre (sn); 0 = hiç solmaz. Yeni değer bir sonraki satırla geçerli olur. */
    var historyFade: Double = SubtitleStyle.DEFAULT_HISTORY_FADE.toDouble()

    private var current: Current? = null
    private var previous: Slot? = null
    private var older: Slot? = null
    /** "Geçmiş"teki eski satırlar, eskiden yeniye (en yeni satır [current]). */
    private var past: List<Slot> = emptyList()
    private var lastId = 0

    /** Durumun birebir kopyası (yazmadan önce; [LiveStatus] eski kopyayı değiştirmez). */
    fun copy(): SubtitleStack = SubtitleStack().also {
        it.stackPrevious = stackPrevious
        it.history = history
        it.historyLines = historyLines
        it.historyFade = historyFade
        it.current = current
        it.previous = previous
        it.older = older
        it.past = past
        it.lastId = lastId
    }

    private val state: List<Any?>
        get() = listOf(stackPrevious, history, historyLines, historyFade, current, previous, older, past, lastId)

    override fun equals(other: Any?): Boolean = other is SubtitleStack && state == other.state

    override fun hashCode(): Int = state.hashCode()

    /** Ayarlardaki görünümden önceki satır ayarlarını birden alır. */
    fun configure(style: SubtitleStyle) {
        stackPrevious = style.stackPrevious
        history = style.history
        historyLines = style.historyLines
        historyFade = SubtitleStyle.clampedHistoryFade(style.historyFade).toDouble()
    }

    /** Ekranda hiçbir satır yok. */
    fun isEmpty(now: Double): Boolean = lines(now).isEmpty()

    /**
     * Yeni altyazı. [durationMs]: bilgisayarın bildirdiği süre (0 ya da eksi ise yazının uzunluğundan hesaplanır).
     * [replaces]: satır öncekinin uzamış ya da düzelmiş okumasıdır; önceki üste çıkmaz, bunun yerine geçer (üstteki daha
     * eski satırlar kalır).
     */
    fun show(text: String, durationMs: Int, paragraphs: Boolean = false, replaces: Boolean = false, now: Double) {
        prune(now)
        if (history) return showInHistory(text, durationMs, paragraphs, replaces, now)
        val shown = current
        // Önceki satır kısa göründüyse yeni satırın üstünde kalır. Aynı cümlenin başka bir okunuşu ikinci çeviri gibi
        // durmasın diye üste çıkmaz; görev paneli gibi çok satırlı yazılar da üst üste binmez.
        if (replaces && shown != null && !paragraphs) {
            // Üstteki satırlar olduğu gibi kalır.
        } else if (stackPrevious && shown != null && now - shown.shownAt < STACK_WITHIN && !paragraphs && !shown.paragraphs &&
            !sameLine(shown.text, text) && !withinLines(shown.text, text)) {
            pushPrevious(shown.text, now)
        } else if (paragraphs || !withinLines(shown?.text ?: "", text)) {
            previous = null
            older = null
        }
        // Aynı anda konuşan kişiler tek satırda birleşir (her konuşan kendi satırında): üstte kalan önceki satır yeni satırın
        // içinde zaten varsa ikinci kez görünmez (TV: dropRepeated).
        previous?.let { if (withinLines(it.text, text)) previous = null }
        older?.let { if (withinLines(it.text, text)) older = null }
        val reading = reading(text)
        val visible = visible(durationMs, reading)
        current = Current(nextId(), text, paragraphs, now, now + visible, now + minOf(HOLD_MAX, reading))
    }

    /** Bilgisayardan gelen "temizle": yazı okunacak kadar görünmediyse kalan süre dolunca kalkar. */
    fun clear(now: Double) {
        prune(now)
        val shown = current ?: return
        // "Geçmiş"te oyundaki satırın kalkması çeviriyi kaldırmaz; geçmiş [historyFade] dolunca solar.
        if (history && !shown.paragraphs) return
        if (shown.holdUntil <= now) hide() else current = shown.copy(hideAt = shown.holdUntil)
    }

    /** Her şeyi hemen kaldırır (çeviri durdu). */
    fun hide() {
        current = null
        previous = null
        older = null
        past = emptyList()
    }

    /** [now] anında görünen satırlar, yukarıdan aşağıya. */
    fun lines(now: Double): List<Line> {
        val shown = current ?: return emptyList()
        if (now >= shown.hideAt) return emptyList()
        if (history) {
            val fading = now >= shown.hideAt - HISTORY_FADE_OUT
            if (shown.paragraphs) return listOf(Line(shown.id, shown.text, Line.Role.CURRENT, paragraphs = true, fading = fading))
            val count = past.size
            return past.mapIndexed { index, slot ->
                Line(slot.id, slot.text, Line.Role.HISTORY, fading = fading, dim = historyOpacity(count - index, historyLines))
            } + Line(shown.id, shown.text, Line.Role.CURRENT, fading = fading)
        }
        val result = mutableListOf<Line>()
        for ((slot, role) in listOf(older to Line.Role.OLDER, previous to Line.Role.PREVIOUS)) {
            if (slot == null || now >= slot.hideAt) continue
            result += Line(slot.id, slot.text, role, fading = now >= slot.fadeAt)
        }
        result += Line(shown.id, shown.text, Line.Role.CURRENT, paragraphs = shown.paragraphs)
        return result
    }

    /** Görünümün değişeceği bir sonraki an (satır solmaya başlar ya da kalkar); değişecek bir şey yoksa null. */
    fun nextChange(after: Double): Double? {
        val shown = current ?: return null
        if (after >= shown.hideAt) return null
        if (history) {
            if (shown.hideAt.isInfinite()) return null
            return listOf(shown.hideAt - HISTORY_FADE_OUT, shown.hideAt).filter { it > after }.minOrNull()
        }
        val times = mutableListOf(shown.hideAt)
        for (slot in listOfNotNull(older, previous)) times += listOf(slot.fadeAt, slot.hideAt)
        return times.filter { it > after }.minOrNull()
    }

    /**
     * "Geçmiş"te yeni satır: en yeni satır kimliğini koruyarak geçmişe geçer (görev paneli gelince de; panel tek başına
     * görünür, kalkınca her şey kalkar); aynı cümlenin yeni okunuşu (ya da [replaces]) yerine geçer; geçmişte zaten olan
     * satır ikinci kez durmaz; en çok [historyLines] satır. Süre: okuma süresi ile [historyFade]'den uzunu, sonra 1 sn
     * solma; [historyFade] 0 ise satırlar yeni satır gelene dek kalır.
     */
    private fun showInHistory(text: String, durationMs: Int, paragraphs: Boolean, replaces: Boolean, now: Double) {
        previous = null
        older = null
        var id: Int? = null
        val shown = current
        if (shown != null && !shown.paragraphs) {
            if (!paragraphs && (replaces || sameLine(shown.text, text) || withinLines(shown.text, text))) {
                // Aynı cümle: yerinde değişir (kayma yok).
                id = shown.id
            } else {
                past = past + Slot(shown.id, shown.text, shown.shownAt)
            }
        }
        // Geçmişte zaten duran satır (yeniden okunan cümle, birleşmiş konuşanlar) ikinci kez görünmez.
        if (!paragraphs) past = past.filterNot { sameLine(it.text, text) || withinLines(it.text, text) }
        trimPast()
        val reading = reading(text)
        val visible = visible(durationMs, reading)
        val stay = when {
            paragraphs -> visible
            historyFade > 0 -> maxOf(visible, historyFade) + HISTORY_FADE_OUT
            else -> Double.POSITIVE_INFINITY
        }
        current = Current(id ?: nextId(), text, paragraphs, now, now + stay, now + minOf(HOLD_MAX, reading))
    }

    /** Geçmiş en çok `historyLines - 1` eski satır tutar (en yeni satırla birlikte [historyLines]); en eskiler düşer. */
    private fun trimPast() {
        val keep = maxOf(0, historyLines - 1)
        if (past.size > keep) past = past.takeLast(keep)
    }

    /** Önceki satır üste çıkar. Orada hâlâ tam görünen bir satır varsa o da bir üst sıraya (iki önceki) kayar. */
    private fun pushPrevious(text: String, now: Double) {
        val shown = previous
        older = if (shown != null && now < shown.fadeAt && !sameLine(shown.text, text)) Slot(nextId(), shown.text, now) else null
        previous = Slot(nextId(), text, now)
    }

    /** Süresi dolan satırları atar; son satır kalktıysa üsttekiler de kalkar (TV'deki hideSubtitle gibi). */
    private fun prune(now: Double) {
        current?.let { if (now >= it.hideAt) hide() }
        previous?.let { if (now >= it.hideAt) previous = null }
        older?.let { if (now >= it.hideAt) older = null }
    }

    private fun nextId(): Int {
        lastId += 1
        return lastId
    }

    companion object {
        /** Yeni satır öncekinden bu süre içinde gelirse önceki üstte kalır. */
        const val STACK_WITHIN = 1.5
        /** Üstteki satırın tam görünür kaldığı süre; sonra solmaya başlar. */
        const val PREVIOUS_HOLD = 1.5
        const val PREVIOUS_FADE = 0.4
        /** Yeni satırla yer değiştirmedikçe hiçbir satır bundan kısa görünmez. */
        const val MIN_VISIBLE = 1.2
        /** "Temizle" olayı satırı okuma süresinden erken kaldırmaz; bu sürenin üst sınırı. */
        const val HOLD_MAX = 5.0
        /** "Geçmiş" tamamen solarak kalkarken geçen süre. */
        const val HISTORY_FADE_OUT = 1.0
        /** Geçmişin en eski satırının opaklığı (en yeni satır 1). */
        const val HISTORY_MIN_OPACITY = 0.55

        private fun reading(text: String): Double = 2 + text.length * 0.06

        private fun visible(durationMs: Int, reading: Double): Double =
            if (durationMs > 0) maxOf(MIN_VISIBLE, durationMs / 1000.0) else minOf(8.0, reading)

        /**
         * "Geçmiş"te en yeni satırdan [age] sıra yukarıdaki satırın opaklığı: en yeni 1, `lines - 1` sıra yukarıdaki (en
         * eski) 0,55; arası eşit adımlarla (5 satırda 1 · 0,89 · 0,78 · 0,66 · 0,55).
         */
        fun historyOpacity(age: Int, lines: Int): Double {
            val steps = maxOf(1, SubtitleStyle.clampedHistoryLines(lines) - 1)
            val clamped = age.coerceIn(0, steps)
            return 1 - (1 - HISTORY_MIN_OPACITY) * clamped / steps
        }

        /**
         * `a`'nın her satırı `b`'nin satırlarından biriyle aynı mı ([sameLine]): `b`, `a`'yı da içeren çok konuşanlı satır
         * (TV: withinLines, Windows: WithinLines).
         */
        fun withinLines(a: String, b: String): Boolean {
            if (a.isEmpty() || !b.contains("\n")) return false
            val theirs = b.split("\n")
            return a.split("\n").all { line -> line.isBlank() || theirs.any { sameLine(line, it) } }
        }

        /** Büyük-küçük harf ve noktalama dışında aynı mı, ya da biri ötekinin başı/devamı mı ("Kapı" → "Kapı daha fazla…"). */
        fun sameLine(a: String, b: String): Boolean {
            val x = plain(a)
            val y = plain(b)
            if (x.isEmpty() || y.isEmpty()) return x == y
            // Boşluklar karşılaştırmaya girmez (OCR boşluğu bazen yutar ya da fazladan koyar). Tek sözcüklük satır ise ancak
            // öteki satırda tam sözcük olarak geçerse aynıdır: "No!" ≠ "Not now!", "Go!" ≠ "Going home.".
            val cx = x.replace(" ", "")
            val cy = y.replace(" ", "")
            if (cx == cy) return true
            if (cx.contains(cy)) return y.contains(" ") || " $x ".contains(" $y ")
            if (cy.contains(cx)) return x.contains(" ") || " $y ".contains(" $x ")
            return false
        }

        private val punctuation = " \t\n\r.,!?;:…\"'“”‘’«»()[]-–—".toSet()

        private fun plain(text: String): String =
            text.lowercase().split(Regex("\\s+")).map { word -> word.filterNot { it in punctuation } }
                .filter { it.isNotEmpty() }.joinToString(" ")
    }
}

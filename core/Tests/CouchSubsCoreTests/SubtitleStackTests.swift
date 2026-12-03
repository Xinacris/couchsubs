// SPDX-License-Identifier: AGPL-3.0-only

import XCTest
@testable import CouchSubsCore

/// Bilgisayar ekranındaki pencere TV uygulamasıyla (tv-webos/app.js) aynı satırları aynı sürelerle göstermeli.
final class SubtitleStackTests: XCTestCase {
    private func texts(_ stack: SubtitleStack, at now: TimeInterval) -> [String] { stack.lines(at: now).map(\.text) }

    func testLineStaysForGivenDuration() {
        var stack = SubtitleStack()
        stack.show("Kapıyı aç.", durationMs: 4000, now: 0)
        XCTAssertEqual(texts(stack, at: 3.9), ["Kapıyı aç."])
        XCTAssertTrue(stack.isEmpty(at: 4))
    }

    func testVeryShortDurationStillShowsMinimumTime() {
        var stack = SubtitleStack()
        stack.show("Evet.", durationMs: 100, now: 0)
        XCTAssertFalse(stack.isEmpty(at: 1.1))
        XCTAssertTrue(stack.isEmpty(at: 1.2))
    }

    func testMissingDurationComesFromLength() {
        var stack = SubtitleStack()
        stack.show("Evet.", durationMs: 0, now: 0)
        // 2 sn + 5 harf × 60 ms
        XCTAssertFalse(stack.isEmpty(at: 2.29))
        XCTAssertTrue(stack.isEmpty(at: 2.31))
    }

    /// Aynı anda konuşanlar tek satırda birleşince (her konuşan kendi satırında) önceki satırlar ikinci kez görünmez.
    func testJoinedSpeakersDoNotRepeatPreviousLines() {
        var stack = SubtitleStack()
        stack.show("Satıcı: Bugün ne alırsın?", durationMs: 6000, now: 0)
        stack.show("Şoför: Çek arabayı!", durationMs: 6000, now: 0.3)
        stack.show("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!", durationMs: 6000, replaces: true, now: 0.6)
        XCTAssertEqual(texts(stack, at: 0.7), ["Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!"])
        stack.show("Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!\nÇocuk: Bak!", durationMs: 6000, now: 0.9)
        XCTAssertEqual(texts(stack, at: 1), ["Satıcı: Bugün ne alırsın?\nŞoför: Çek arabayı!\nÇocuk: Bak!"])
        XCTAssertTrue(SubtitleStack.withinLines("Şoför: Çek arabayı!", "Satıcı: Ne?\nŞoför: Çek arabayı!"))
        XCTAssertFalse(SubtitleStack.withinLines("Çocuk: Bak!", "Satıcı: Ne?\nŞoför: Çek arabayı!"))
        XCTAssertFalse(SubtitleStack.withinLines("Kapı", "Kapı"))
    }

    func testFastSpeechStacksUpToThreeLines() {
        var stack = SubtitleStack()
        stack.show("Birinci", durationMs: 8000, now: 0)
        stack.show("İkinci", durationMs: 8000, now: 0.5)
        stack.show("Üçüncü", durationMs: 8000, now: 1)
        let lines = stack.lines(at: 1)
        XCTAssertEqual(lines.map(\.text), ["Birinci", "İkinci", "Üçüncü"])
        XCTAssertEqual(lines.map(\.role), [.older, .previous, .current])
        // Dördüncü satır en eskiyi düşürür.
        stack.show("Dördüncü", durationMs: 8000, now: 1.5)
        XCTAssertEqual(texts(stack, at: 1.5), ["İkinci", "Üçüncü", "Dördüncü"])
    }

    /// Ayarlarda "önceki satırları üstte tut" kapalıyken hızlı konuşmada da yeni satır eskisinin yerine geçer.
    func testFastSpeechReplacesTheLineWhenStackingIsOff() {
        var stack = SubtitleStack()
        stack.stackPrevious = false
        stack.show("Birinci", durationMs: 8000, now: 0)
        stack.show("İkinci", durationMs: 8000, now: 0.5)
        XCTAssertEqual(texts(stack, at: 0.5), ["İkinci"])
    }

    func testSlowSpeechReplacesTheLine() {
        var stack = SubtitleStack()
        stack.show("Birinci", durationMs: 8000, now: 0)
        stack.show("İkinci", durationMs: 8000, now: 2)
        XCTAssertEqual(texts(stack, at: 2), ["İkinci"])
    }

    func testPreviousLineFadesThenGoes() {
        var stack = SubtitleStack()
        stack.show("Birinci", durationMs: 8000, now: 0)
        stack.show("İkinci", durationMs: 8000, now: 1)
        XCTAssertEqual(stack.lines(at: 2.4).first?.fading, false)
        XCTAssertEqual(stack.lines(at: 2.6).first?.fading, true)
        XCTAssertEqual(texts(stack, at: 2.9), ["İkinci"])
        XCTAssertEqual(stack.nextChange(after: 1), 2.5)
        XCTAssertEqual(stack.nextChange(after: 2.5), 2.9)
        XCTAssertEqual(stack.nextChange(after: 2.9), 9)
    }

    func testSameSentenceReadAgainDoesNotStack() {
        var stack = SubtitleStack()
        stack.show("Kapı", durationMs: 8000, now: 0)
        stack.show("Kapı daha fazla açılmıyor.", durationMs: 8000, now: 0.5)
        XCTAssertEqual(texts(stack, at: 0.5), ["Kapı daha fazla açılmıyor."])
    }

    /// Bilgisayar "yerine koy" dediyse (aynı cümlenin uzamış okuması) önceki çeviri üste çıkmaz; Türkçeleri birbirini
    /// içermese de. Üstteki daha eski satır yerinde kalır.
    func testRevisedLineReplacesInsteadOfStacking() {
        var stack = SubtitleStack()
        stack.show("Birinci", durationMs: 8000, now: 0)
        stack.show("Vaktimiz yok", durationMs: 8000, now: 0.5)
        stack.show("Bunun için vaktimiz yok, evlat.", durationMs: 8000, replaces: true, now: 0.8)
        XCTAssertEqual(texts(stack, at: 0.8), ["Birinci", "Bunun için vaktimiz yok, evlat."])
        XCTAssertEqual(stack.lines(at: 0.8).map(\.role), [.previous, .current])
    }

    func testParagraphsNeverStack() {
        var stack = SubtitleStack()
        stack.show("Birinci", durationMs: 8000, now: 0)
        stack.show("GÖREV\n• Kapıyı bul", durationMs: 8000, paragraphs: true, now: 0.5)
        XCTAssertEqual(texts(stack, at: 0.5), ["GÖREV\n• Kapıyı bul"])
        XCTAssertEqual(stack.lines(at: 0.5).first?.paragraphs, true)
    }

    /// "Temizle" satırı okunacak kadar görünmeden kaldırmaz.
    func testClearWaitsForReadingTime() {
        var stack = SubtitleStack()
        stack.show("Kapıyı aç.", durationMs: 15000, now: 0)
        stack.clear(now: 1)
        // 2 sn + 10 harf × 60 ms = 2,6 sn
        XCTAssertFalse(stack.isEmpty(at: 2.5))
        XCTAssertTrue(stack.isEmpty(at: 2.61))
    }

    func testClearAfterReadingTimeHidesAtOnce() {
        var stack = SubtitleStack()
        stack.show("Birinci", durationMs: 15000, now: 0)
        stack.show("İkinci", durationMs: 15000, now: 1)
        stack.clear(now: 4)
        XCTAssertTrue(stack.isEmpty(at: 4))
        XCTAssertNil(stack.nextChange(after: 4))
    }

    func testHideRemovesEverything() {
        var stack = SubtitleStack()
        stack.show("Birinci", durationMs: 8000, now: 0)
        stack.show("İkinci", durationMs: 8000, now: 0.5)
        stack.hide()
        XCTAssertTrue(stack.isEmpty(at: 0.5))
    }

    func testDistinctShortSentencesAreStacked() {
        for (first, next) in [("No!", "Not now!"), ("Go!", "Going home."), ("No!", "I know!")] {
            var stack = SubtitleStack()
            stack.show(first, durationMs: 4000, now: 0)
            stack.show(next, durationMs: 4000, now: 0.5)
            XCTAssertEqual(texts(stack, at: 0.5), [first, next])
        }
    }

    func testSameLineIgnoresCaseAndPunctuation() {
        XCTAssertTrue(SubtitleStack.sameLine("Kapıyı aç!", "kapıyı aç."))
        XCTAssertTrue(SubtitleStack.sameLine("Kapı", "Kapı daha fazla…"))
        XCTAssertFalse(SubtitleStack.sameLine("Evet", "Hayır"))
        // OCR'ın boşluk farkı ve yazılırken okunan satır (birden çok sözcük) yine aynı satırdır.
        XCTAssertTrue(SubtitleStack.sameLine("Kapıyı aç!", "Kapıyıaç"))
        XCTAssertTrue(SubtitleStack.sameLine("Kapıyı a", "Kapıyı aç!"))
        XCTAssertFalse(SubtitleStack.sameLine("No!", "Not now!"))
    }

    // MARK: - Geçmiş (sohbet geçmişi gibi)

    private func historyStack(lines: Int = 5, fade: TimeInterval = 20) -> SubtitleStack {
        var stack = SubtitleStack()
        stack.history = true
        stack.historyLines = lines
        stack.historyFade = fade
        return stack
    }

    /// Yeni satır gelince eskiler yukarı kayar, en yenisi en altta; en çok `historyLines` satır, en eskisi düşer. Satır
    /// geçmişe geçerken kimliğini korur (görünüm onu yerinden yukarı kaydırır).
    func testHistoryKeepsLastLinesOldestOnTop() {
        var stack = historyStack(lines: 3)
        stack.show("Bir", durationMs: 2000, now: 0)
        let first = stack.lines(at: 0)[0].id
        stack.show("İki", durationMs: 2000, now: 5)
        stack.show("Üç", durationMs: 2000, now: 10)
        XCTAssertEqual(texts(stack, at: 10), ["Bir", "İki", "Üç"])
        XCTAssertEqual(stack.lines(at: 10).map(\.role), [.history, .history, .current])
        XCTAssertEqual(stack.lines(at: 10)[0].id, first)
        stack.show("Dört", durationMs: 2000, now: 12)
        XCTAssertEqual(texts(stack, at: 12), ["İki", "Üç", "Dört"])
    }

    /// Eskiler kademeli solar: en yeni 1, en eski 0,55.
    func testHistoryOpacitySteps() {
        var stack = historyStack(lines: 5)
        for (i, text) in ["A satırı", "B satırı", "C satırı", "D satırı", "E satırı"].enumerated() {
            stack.show(text, durationMs: 2000, now: Double(i))
        }
        let dims = stack.lines(at: 4).map(\.dim)
        XCTAssertEqual(dims.count, 5)
        XCTAssertEqual(dims.first!, 0.55, accuracy: 0.001)
        XCTAssertEqual(dims.last!, 1, accuracy: 0.001)
        XCTAssertEqual(dims, dims.sorted())
        XCTAssertEqual(SubtitleStack.historyOpacity(age: 1, lines: 5), 0.8875, accuracy: 0.001)
        XCTAssertEqual(SubtitleStack.historyOpacity(age: 9, lines: 3), 0.55, accuracy: 0.001)
    }

    /// "Temizle" geçmişi kaldırmaz; süre dolunca hepsi birlikte solar, sonra kalkar.
    func testHistoryIgnoresClearAndFadesAfterQuietTime() {
        var stack = historyStack(lines: 5, fade: 20)
        stack.show("Bir", durationMs: 2000, now: 0)
        stack.show("İki", durationMs: 2000, now: 3)
        stack.clear(now: 6)
        XCTAssertEqual(texts(stack, at: 10), ["Bir", "İki"])
        XCTAssertEqual(stack.lines(at: 22.9).map(\.fading), [false, false])
        XCTAssertEqual(stack.nextChange(after: 10), 23)
        XCTAssertEqual(stack.lines(at: 23.5).map(\.fading), [true, true])
        XCTAssertTrue(stack.isEmpty(at: 24))
    }

    /// "Hiç solmasın": satırlar yeni satır gelene dek kalır; değişecek an yoktur.
    func testHistoryNeverFades() {
        var stack = historyStack(fade: 0)
        stack.show("Bir", durationMs: 2000, now: 0)
        XCTAssertEqual(texts(stack, at: 3600), ["Bir"])
        XCTAssertNil(stack.nextChange(after: 1))
        stack.hide()
        XCTAssertTrue(stack.isEmpty(at: 1))
    }

    /// Aynı cümlenin yeni okunuşu (ya da `replaces`) yerine geçer, kaymaz; geçmişte olan satır ikinci kez durmaz.
    func testHistoryDoesNotRepeatTheSameLine() {
        var stack = historyStack()
        stack.show("Kapı", durationMs: 2000, now: 0)
        let id = stack.lines(at: 0)[0].id
        stack.show("Kapı daha fazla dayanmaz.", durationMs: 2000, now: 0.5)
        XCTAssertEqual(texts(stack, at: 0.5), ["Kapı daha fazla dayanmaz."])
        XCTAssertEqual(stack.lines(at: 0.5)[0].id, id)
        stack.show("Kaç!", durationMs: 2000, now: 1)
        stack.show("Kaçç", durationMs: 2000, replaces: true, now: 1.2)
        XCTAssertEqual(texts(stack, at: 1.2), ["Kapı daha fazla dayanmaz.", "Kaçç"])
        stack.show("Lucia: Ne?", durationMs: 2000, now: 2)
        stack.show("Kapı daha fazla dayanmaz.", durationMs: 2000, now: 3)
        XCTAssertEqual(texts(stack, at: 3), ["Kaçç", "Lucia: Ne?", "Kapı daha fazla dayanmaz."])
    }

    /// Görev paneli geçmişe girmez, görünürken tek başınadır; sonraki satırda geçmiş yine görünür.
    func testHistoryParagraphsShowAlone() {
        var stack = historyStack()
        stack.show("Bir", durationMs: 2000, now: 0)
        stack.show("GÖREV\nKasayı bul", durationMs: 4000, paragraphs: true, now: 1)
        XCTAssertEqual(texts(stack, at: 1), ["GÖREV\nKasayı bul"])
        stack.show("İki", durationMs: 2000, now: 2)
        XCTAssertEqual(texts(stack, at: 2), ["Bir", "İki"])
    }

    /// Geçmiş kapanınca eski satırlar hemen gider; satır sayısı küçülünce fazlası düşer; ayarlar görünümden alınır.
    func testHistorySettingsFromStyle() {
        var stack = historyStack(lines: 5)
        for (i, text) in ["A satırı", "B satırı", "C satırı", "D satırı"].enumerated() {
            stack.show(text, durationMs: 2000, now: Double(i))
        }
        stack.historyLines = 3
        XCTAssertEqual(texts(stack, at: 3), ["B satırı", "C satırı", "D satırı"])
        var style = SubtitleStyle()
        style.history = false
        stack.configure(style)
        XCTAssertEqual(texts(stack, at: 3), ["D satırı"])
        style.history = true
        style.historyLines = 99
        style.historyFade = 0
        stack.configure(style)
        XCTAssertEqual(stack.historyLines, 8)
        XCTAssertEqual(stack.historyFade, 0)
    }
}

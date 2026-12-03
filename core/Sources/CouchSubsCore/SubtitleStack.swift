// SPDX-License-Identifier: AGPL-3.0-only

import Foundation

/// TV uygulamasındaki altyazı yığınının (tv-webos/app.js: showSubtitle, onClear, showPrevious) aynısı; bilgisayar
/// ekranındaki altyazı penceresi bunu kullanır, böylece ekranda TV'dekiyle aynı satırlar aynı sürelerle görünür.
///
/// Hızlı konuşmada önceki satır yeni satırın üstünde küçük ve soluk kalır, sonra solarak kalkar; üç kişi art arda
/// konuşursa iki önceki satır da en üstte durur (en çok üç satır). Zaman dışarıdan verilir (saniye); testler saati
/// kendisi ilerletir. Windows'taki `SubtitleStack` ile aynı kurallar.
///
/// "Geçmiş" (`history`, sohbet geçmişi gibi): son `historyLines` satır alt alta kalır, en yenisi en altta tam opak; yeni satır
/// gelince en yeni satır kimliğini koruyarak geçmişe geçer (görünüm onu yukarı kaydırır), en eskisi düşer. Eskiler kademeli
/// solar (%100 → %55, `historyOpacity`). "Temizle" geçmişi kaldırmaz; `historyFade` sn yeni satır gelmezse hepsi birlikte
/// solarak kalkar (0 = hiç solmaz). Görev paneli gibi satır satır yazılar geçmişe girmez, görünürken geçmiş gizli kalır.
/// Aynı kurallar: TV (tv-webos/app.js showHistory), Windows `SubtitleStack`, Android `SubtitleStack`.
public struct SubtitleStack: Equatable, Sendable {
    /// Yeni satır öncekinden bu süre içinde gelirse önceki üstte kalır.
    public static let stackWithin: TimeInterval = 1.5
    /// Üstteki satırın tam görünür kaldığı süre; sonra solmaya başlar.
    public static let previousHold: TimeInterval = 1.5
    public static let previousFade: TimeInterval = 0.4
    /// Yeni satırla yer değiştirmedikçe hiçbir satır bundan kısa görünmez.
    public static let minVisible: TimeInterval = 1.2
    /// "Temizle" olayı satırı okuma süresinden erken kaldırmaz; bu sürenin üst sınırı.
    public static let holdMax: TimeInterval = 5

    /// Ekrandaki bir satır.
    public struct Line: Equatable, Identifiable, Sendable {
        public enum Role: Equatable, Sendable {
            /// Son gelen satır (en altta, tam boy).
            case current
            /// Bir önceki satır (üstünde, küçük ve soluk).
            case previous
            /// İki önceki satır (en üstte, daha soluk).
            case older
            /// "Geçmiş"te en yeni satırın üstünde duran eski satır (`dim` kadar opak).
            case history
        }

        public let id: Int
        public let text: String
        public let role: Role
        /// Başlık ve maddeli yazılar (görev paneli gibi) satır satır, sola yaslı gösterilir.
        public let paragraphs: Bool
        /// Üstteki satır solarak kalkıyor ("Geçmiş"te: bütün geçmiş solarak kalkıyor).
        public let fading: Bool
        /// "Geçmiş"te satırın opaklığı (en yeni 1, en eski 0,55; `SubtitleStack.historyOpacity`); öbür rollerde 1.
        public let dim: Double

        /// Görünümde kullanılacak metin ve yazı boyu çarpanı: uzun çeviri en çok 3 satıra dengeli bölünür
        /// (bkz. `SubtitleWrap`). Görev paneli gibi satır satır yazılar olduğu gibi kalır.
        public var wrapped: SubtitleWrap.Result {
            paragraphs ? SubtitleWrap.Result(text: text, scale: 1) : SubtitleWrap.fit(text)
        }

        public init(id: Int, text: String, role: Role, paragraphs: Bool = false, fading: Bool = false, dim: Double = 1) {
            self.id = id
            self.text = text
            self.role = role
            self.paragraphs = paragraphs
            self.fading = fading
            self.dim = dim
        }
    }

    private struct Current: Equatable, Sendable {
        var id: Int
        var text: String
        var paragraphs: Bool
        var shownAt: TimeInterval
        var hideAt: TimeInterval
        var holdUntil: TimeInterval
    }

    private struct Slot: Equatable, Sendable {
        var id: Int
        var text: String
        var shownAt: TimeInterval

        var fadeAt: TimeInterval { shownAt + SubtitleStack.previousHold }
        var hideAt: TimeInterval { fadeAt + SubtitleStack.previousFade }
    }

    /// "Geçmiş" tamamen solarak kalkarken geçen süre.
    public static let historyFadeOut: TimeInterval = 1
    /// Geçmişin en eski satırının opaklığı (en yeni satır 1).
    public static let historyMinOpacity = 0.55
    /// "Geçmiş"te yeni satır gelince eskilerin yukarı kayma süresi (en üstten düşen satır da bu sürede solar).
    public static let historySlide: TimeInterval = 0.28

    /// Satırların solarak kalkma süresi: "Geçmiş"te bütün blok 1 sn'de, öbür modlarda üstteki satır 0,4 sn'de.
    public static func fadeDuration(history: Bool) -> TimeInterval { history ? historyFadeOut : previousFade }

    /// Kapalıysa önceki satır üste çıkmaz, yeni satır eskisinin yerine geçer (ayarlardaki seçenek).
    public var stackPrevious = true
    /// "Geçmiş" açık mı (Ayarlar › Altyazı › Önceki Satırlar › Geçmiş). Kapanınca geçmiş hemen silinir.
    public var history = false {
        didSet { if !history { past = [] } }
    }
    /// Geçmişte ekranda kalan en çok satır (en yeni dahil), 3–8.
    public var historyLines = SubtitleStyle.defaultHistoryLines {
        didSet {
            historyLines = SubtitleStyle.clampedHistoryLines(historyLines)
            trimPast()
        }
    }
    /// Yeni satır gelmezse geçmişin solmaya başladığı süre (sn); 0 = hiç solmaz. Yeni değer bir sonraki satırla geçerli olur.
    public var historyFade: TimeInterval = TimeInterval(SubtitleStyle.defaultHistoryFade)

    private var current: Current?
    private var previous: Slot?
    private var older: Slot?
    /// "Geçmiş"teki eski satırlar, eskiden yeniye (en yeni satır `current`).
    private var past: [Slot] = []
    private var lastId = 0

    /// Ayarlardaki görünümden üç geçmiş ayarını birden alır.
    public mutating func configure(_ style: SubtitleStyle) {
        stackPrevious = style.stackPrevious
        history = style.history
        historyLines = style.historyLines
        historyFade = TimeInterval(style.historyFade)
    }

    /// "Geçmiş"te en yeni satırdan `age` sıra yukarıdaki satırın opaklığı: en yeni 1, `historyLines - 1` sıra yukarıdaki
    /// (en eski) 0,55; arası eşit adımlarla (5 satırda 1 · 0,89 · 0,78 · 0,66 · 0,55).
    public static func historyOpacity(age: Int, lines: Int) -> Double {
        let steps = max(1, SubtitleStyle.clampedHistoryLines(lines) - 1)
        let age = min(max(0, age), steps)
        return 1 - (1 - historyMinOpacity) * Double(age) / Double(steps)
    }

    public init() {}

    /// Ekranda hiçbir satır yok.
    public func isEmpty(at now: TimeInterval) -> Bool { lines(at: now).isEmpty }

    /// Yeni altyazı. `durationMs`: bilgisayarın bildirdiği süre (0 ya da eksi ise yazının uzunluğundan hesaplanır).
    /// `replaces`: bilgisayar bu satırı öncekinin uzamış ya da düzelmiş okuması saydı; önceki üste çıkmaz, bunun
    /// yerine geçer (üstteki daha eski satırlar kalır).
    public mutating func show(_ text: String, durationMs: Int, paragraphs: Bool = false, replaces: Bool = false,
                              now: TimeInterval) {
        prune(now)
        if history { return showInHistory(text, durationMs: durationMs, paragraphs: paragraphs, replaces: replaces, now: now) }
        // Önceki satır kısa göründüyse yeni satırın üstünde kalır. Aynı cümlenin başka bir okunuşu ikinci çeviri gibi
        // durmasın diye üste çıkmaz; görev paneli gibi çok satırlı yazılar da üst üste binmez.
        if replaces, current != nil, !paragraphs {
            // Üstteki satırlar olduğu gibi kalır.
        } else if stackPrevious, let shown = current, now - shown.shownAt < Self.stackWithin, !paragraphs, !shown.paragraphs,
           !Self.sameLine(shown.text, text), !Self.withinLines(shown.text, text) {
            pushPrevious(shown.text, now: now)
        } else if paragraphs || !Self.withinLines(current?.text ?? "", text) {
            previous = nil
            older = nil
        }
        // Aynı anda konuşan kişiler tek satırda birleşir (her konuşan kendi satırında): üstte kalan önceki satır yeni
        // satırın içinde zaten varsa ikinci kez görünmez (TV: dropRepeated).
        if let slot = previous, Self.withinLines(slot.text, text) { previous = nil }
        if let slot = older, Self.withinLines(slot.text, text) { older = nil }
        let length = Double(text.utf16.count)
        let reading = 2 + length * 0.06
        let visible = durationMs > 0 ? max(Self.minVisible, Double(durationMs) / 1000) : min(8, reading)
        current = Current(id: nextId(), text: text, paragraphs: paragraphs, shownAt: now, hideAt: now + visible,
                          holdUntil: now + min(Self.holdMax, reading))
    }

    /// Bilgisayardan gelen "temizle": yazı okunacak kadar görünmediyse kalan süre dolunca kalkar.
    public mutating func clear(now: TimeInterval) {
        prune(now)
        // "Geçmiş"te oyundaki satırın kalkması çeviriyi kaldırmaz; geçmiş `historyFade` dolunca solar.
        if history, let shown = current, !shown.paragraphs { return }
        guard let shown = current else { return }
        if shown.holdUntil <= now {
            hide()
        } else {
            current?.hideAt = shown.holdUntil
        }
    }

    /// Her şeyi hemen kaldırır (çeviri durdu).
    public mutating func hide() {
        current = nil
        previous = nil
        older = nil
        past = []
    }

    /// `now` anında görünen satırlar, yukarıdan aşağıya.
    public func lines(at now: TimeInterval) -> [Line] {
        guard let shown = current, now < shown.hideAt else { return [] }
        if history {
            let fading = now >= shown.hideAt - Self.historyFadeOut
            if shown.paragraphs {
                return [Line(id: shown.id, text: shown.text, role: .current, paragraphs: true, fading: fading)]
            }
            let count = past.count
            return past.enumerated().map { index, slot in
                Line(id: slot.id, text: slot.text, role: .history, fading: fading,
                     dim: Self.historyOpacity(age: count - index, lines: historyLines))
            } + [Line(id: shown.id, text: shown.text, role: .current, fading: fading)]
        }
        var result: [Line] = []
        for (slot, role) in [(older, Line.Role.older), (previous, .previous)] {
            guard let slot, now < slot.hideAt else { continue }
            result.append(Line(id: slot.id, text: slot.text, role: role, paragraphs: false, fading: now >= slot.fadeAt))
        }
        result.append(Line(id: shown.id, text: shown.text, role: .current, paragraphs: shown.paragraphs, fading: false))
        return result
    }

    /// Görünümün değişeceği bir sonraki an (satır solmaya başlar ya da kalkar); değişecek bir şey yoksa nil.
    public func nextChange(after now: TimeInterval) -> TimeInterval? {
        guard let shown = current, now < shown.hideAt else { return nil }
        if history {
            guard shown.hideAt.isFinite else { return nil }
            return [shown.hideAt - Self.historyFadeOut, shown.hideAt].filter { $0 > now }.min()
        }
        var times = [shown.hideAt]
        for slot in [older, previous].compactMap({ $0 }) { times += [slot.fadeAt, slot.hideAt] }
        return times.filter { $0 > now }.min()
    }

    /// "Geçmiş"te yeni satır: en yeni satır kimliğini koruyarak geçmişe geçer (görev paneli gelince de; panel tek başına
    /// görünür, kalkınca her şey kalkar); aynı cümlenin yeni okunuşu (ya da `replaces`)
    /// yerine geçer; geçmişte zaten olan satır ikinci kez durmaz; en çok `historyLines` satır. Süre: okuma süresi ile
    /// `historyFade`'den uzunu, sonra 1 sn solma; `historyFade` 0 ise satırlar yeni satır gelene dek kalır.
    private mutating func showInHistory(_ text: String, durationMs: Int, paragraphs: Bool, replaces: Bool, now: TimeInterval) {
        previous = nil
        older = nil
        var id: Int?
        if let shown = current, !shown.paragraphs {
            if !paragraphs, replaces || Self.sameLine(shown.text, text) || Self.withinLines(shown.text, text) {
                // Aynı cümle: yerinde değişir (kayma yok).
                id = shown.id
            } else {
                past.append(Slot(id: shown.id, text: shown.text, shownAt: shown.shownAt))
            }
        }
        if !paragraphs {
            // Geçmişte zaten duran satır (yeniden okunan cümle, birleşmiş konuşanlar) ikinci kez görünmez.
            past.removeAll { Self.sameLine($0.text, text) || Self.withinLines($0.text, text) }
        }
        trimPast()
        let length = Double(text.utf16.count)
        let reading = 2 + length * 0.06
        let visible = durationMs > 0 ? max(Self.minVisible, Double(durationMs) / 1000) : min(8, reading)
        let stay = paragraphs ? visible : historyFade > 0 ? max(visible, historyFade) + Self.historyFadeOut : .infinity
        current = Current(id: id ?? nextId(), text: text, paragraphs: paragraphs, shownAt: now, hideAt: now + stay,
                          holdUntil: now + min(Self.holdMax, reading))
    }

    /// Geçmiş en çok `historyLines - 1` eski satır tutar (en yeni satırla birlikte `historyLines`); en eskiler düşer.
    private mutating func trimPast() {
        let keep = max(0, historyLines - 1)
        if past.count > keep { past.removeFirst(past.count - keep) }
    }

    /// Önceki satır üste çıkar. Orada hâlâ tam görünen bir satır varsa o da bir üst sıraya (iki önceki) kayar.
    private mutating func pushPrevious(_ text: String, now: TimeInterval) {
        if let shown = previous, now < shown.fadeAt, !Self.sameLine(shown.text, text) {
            older = Slot(id: nextId(), text: shown.text, shownAt: now)
        } else {
            older = nil
        }
        previous = Slot(id: nextId(), text: text, shownAt: now)
    }

    /// Süresi dolan satırları atar; son satır kalktıysa üsttekiler de kalkar (TV'deki hideSubtitle gibi).
    private mutating func prune(_ now: TimeInterval) {
        if let shown = current, now >= shown.hideAt { hide() }
        if let slot = previous, now >= slot.hideAt { previous = nil }
        if let slot = older, now >= slot.hideAt { older = nil }
    }

    private mutating func nextId() -> Int {
        lastId += 1
        return lastId
    }

    /// Büyük-küçük harf ve noktalama dışında aynı mı, ya da biri ötekinin başı/devamı mı ("Kapı" → "Kapı daha fazla…").
    /// `a`'nın her satırı `b`'nin satırlarından biriyle aynı mı (`sameLine`): `b`, `a`'yı da içeren çok konuşanlı satır
    /// (TV: withinLines, Windows: WithinLines).
    public static func withinLines(_ a: String, _ b: String) -> Bool {
        guard !a.isEmpty, b.contains("\n") else { return false }
        let theirs = b.components(separatedBy: "\n")
        return a.components(separatedBy: "\n").allSatisfy { line in
            line.trimmingCharacters(in: .whitespaces).isEmpty || theirs.contains { sameLine(line, $0) }
        }
    }

    public static func sameLine(_ a: String, _ b: String) -> Bool {
        let x = plain(a)
        let y = plain(b)
        if x.isEmpty || y.isEmpty { return x == y }
        // Boşluklar karşılaştırmaya girmez (OCR boşluğu bazen yutar ya da fazladan koyar). Tek sözcüklük satır ise
        // ancak öteki satırda tam sözcük olarak geçerse aynıdır: "No!" ≠ "Not now!", "Go!" ≠ "Going home.".
        let cx = x.replacingOccurrences(of: " ", with: "")
        let cy = y.replacingOccurrences(of: " ", with: "")
        if cx == cy { return true }
        if cx.contains(cy) { return y.contains(" ") || (" " + x + " ").contains(" " + y + " ") }
        if cy.contains(cx) { return x.contains(" ") || (" " + y + " ").contains(" " + x + " ") }
        return false
    }

    private static let punctuation = Set(" \t\n\r.,!?;:…\"'“”‘’«»()[]-–—")

    private static func plain(_ text: String) -> String {
        text.lowercased().split(whereSeparator: \.isWhitespace)
            .map { String($0.filter { !punctuation.contains($0) }) }
            .filter { !$0.isEmpty }.joined(separator: " ")
    }
}

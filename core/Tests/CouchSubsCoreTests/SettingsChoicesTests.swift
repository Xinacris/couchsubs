// SPDX-License-Identifier: AGPL-3.0-only
import XCTest
@testable import CouchSubsCore

/// Sadeleştirilmiş Ayarlar'ın seçimleri: eski alanlardan okunur, onlara yazılır; "Özel" okumak değer değiştirmez; eski kayıt
/// yüklenip kaydedilince alanlar aynı kalır. Ortak deneme dosyası Fixtures/settings-choices.json (Windows
/// SettingsChoicesTests.cs ve Android SettingsChoicesTest.kt aynı dosyayı okur).
final class SettingsChoicesTests: XCTestCase {
    private func fixture() throws -> [String: Any] {
        let url = Bundle.module.url(forResource: "Fixtures", withExtension: nil)!.appendingPathComponent("settings-choices.json")
        return try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as! [String: Any]
    }

    private func cases(_ group: String, _ kind: String) throws -> [[String: Any]] {
        ((try fixture()[group] as! [String: Any])[kind] as! [[String: Any]])
    }

    private func set(_ fields: [String: Any], on settings: inout UserSettings) {
        for (name, value) in fields {
            switch name {
            case "autoScreenText": settings.autoScreenText = value as! Bool
            case "gameAreaPresets": settings.gameAreaPresets = value as! Bool
            case "screenTextPhone": settings.screenTextPhone = value as! Bool
            case "screenTextMission": settings.screenTextMission = value as! Bool
            case "screenTextHelp": settings.screenTextHelp = value as! Bool
            case "screenTextMenus": settings.screenTextMenus = value as! Bool
            case "screenTextOther": settings.screenTextOther = value as! Bool
            case "autoReadGamePhone": settings.autoReadGamePhone = value as! Bool
            case "phoneMessagesPanel": settings.phoneMessagesPanel = value as! Bool
            case "drawScreenInPlace": settings.drawScreenInPlace = value as! Bool
            case "gamePacks": settings.gamePacks = value as! Bool
            case "packOnlySubtitles": settings.packOnlySubtitles = value as! Bool
            case "misreadWaitMs": settings.misreadWaitMs = value as! Int
            case "partialWaitMs": settings.partialWaitMs = value as! Int
            case "speakerColors": settings.speakerColors = value as! Bool
            case "nameColorMode": settings.style.nameColorMode = NameColorMode(rawValue: value as! String)!
            case "fastSubtitleDetection": settings.fastSubtitleDetection = value as! Bool
            case "setTextApart": settings.setTextApart = value as! Bool
            case "screenTextBeside": settings.screenTextBeside = value as! Bool
            case "stackPrevious": settings.style.stackPrevious = value as! Bool
            case "history": settings.style.history = value as! Bool
            case "historyLines": settings.style.historyLines = value as! Int
            case "historyFade": settings.style.historyFade = value as! Int
            default: XCTFail("bilinmeyen alan \(name)")
            }
        }
    }

    private func value(_ name: String, in settings: UserSettings) -> AnyHashable {
        switch name {
        case "autoScreenText": settings.autoScreenText
        case "gameAreaPresets": settings.gameAreaPresets
        case "screenTextPhone": settings.screenTextPhone
        case "screenTextMission": settings.screenTextMission
        case "screenTextHelp": settings.screenTextHelp
        case "screenTextMenus": settings.screenTextMenus
        case "screenTextOther": settings.screenTextOther
        case "autoReadGamePhone": settings.autoReadGamePhone
        case "phoneMessagesPanel": settings.phoneMessagesPanel
        case "drawScreenInPlace": settings.drawScreenInPlace
        case "gamePacks": settings.gamePacks
        case "packOnlySubtitles": settings.packOnlySubtitles
        case "misreadWaitMs": settings.misreadWaitMs
        case "partialWaitMs": settings.partialWaitMs
        case "speakerColors": settings.speakerColors
        case "nameColorMode": settings.style.nameColorMode.rawValue
        case "fastSubtitleDetection": settings.fastSubtitleDetection
        case "setTextApart": settings.setTextApart
        case "screenTextBeside": settings.screenTextBeside
        case "stackPrevious": settings.style.stackPrevious
        case "history": settings.style.history
        case "historyLines": settings.style.historyLines
        case "historyFade": settings.style.historyFade
        default: "?\(name)"
        }
    }

    private func settings(_ fields: Any?) -> UserSettings {
        var settings = UserSettings()
        set(fields as? [String: Any] ?? [:], on: &settings)
        return settings
    }

    private func expect(_ fields: Any?, in settings: UserSettings, _ label: String) {
        for (name, expected) in fields as! [String: Any] {
            let actual = value(name, in: settings)
            switch actual.base {
            case let flag as Bool: XCTAssertEqual(flag, expected as? Bool, "\(label): \(name)")
            case let number as Int: XCTAssertEqual(number, expected as? Int, "\(label): \(name)")
            default: XCTAssertEqual(actual.base as? String, expected as? String, "\(label): \(name)")
            }
        }
    }

    /// Okunan seçimin adı (Özel = custom).
    private func read(_ group: String, _ settings: UserSettings, inPlace: Bool) -> String {
        switch group {
        case "screenText": settings.screenTextChoice.rawValue
        case "buttonPrompts": settings.translatesButtonPrompts ? "on" : "off"
        case "gamePhone": settings.gamePhoneChoice(inPlaceAvailable: inPlace).rawValue
        case "gamePacks": settings.gamePacksChoice.rawValue
        case "pace": settings.translationPace?.rawValue ?? "custom"
        case "previousLines": settings.previousLinesChoice.rawValue
        default: settings.nameColorChoice.rawValue
        }
    }

    private func write(_ group: String, _ choice: String, _ settings: inout UserSettings, inPlace: Bool) {
        switch group {
        case "screenText": settings.screenTextChoice = ScreenTextChoice(rawValue: choice)!
        case "buttonPrompts": settings.translatesButtonPrompts = choice == "on"
        case "gamePhone": settings.setGamePhoneChoice(GamePhoneChoice(rawValue: choice)!, inPlaceAvailable: inPlace)
        case "gamePacks": settings.gamePacksChoice = GamePacksChoice(rawValue: choice)!
        case "pace": settings.translationPace = TranslationPace(rawValue: choice)
        case "previousLines": settings.previousLinesChoice = PreviousLinesChoice(rawValue: choice)!
        default: settings.nameColorChoice = NameColorMode(rawValue: choice)!
        }
    }

    private let groups = ["screenText", "buttonPrompts", "gamePhone", "gamePacks", "pace", "nameColor", "previousLines"]

    /// Sözlük alanlarının sırası her kodlamada değişebilir; karşılaştırma sıralı anahtarlarla yapılır (CI'de aynı boyda
    /// ama farklı sırada iki kodlama testReadTable'ı düşürüyordu).
    private func sortedJSON(_ settings: UserSettings) throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        return try encoder.encode(settings)
    }

    func testReadTable() throws {
        for group in groups {
            for item in try cases(group, "read") {
                let label = "\(group): \(item["name"] as! String)"
                let settings = settings(item["fields"])
                let before = try sortedJSON(settings)
                XCTAssertEqual(read(group, settings, inPlace: item["inPlaceAvailable"] as? Bool ?? false), item["choice"] as? String, label)
                // Okumak (Özel dahil) hiçbir değeri değiştirmez.
                XCTAssertEqual(try sortedJSON(settings), before, label)
            }
        }
    }

    func testWriteTable() throws {
        for group in groups {
            for item in try cases(group, "write") {
                let label = "\(group): \(item["name"] as! String)"
                let inPlace = item["inPlaceAvailable"] as? Bool ?? false
                var settings = settings(item["from"])
                write(group, item["choice"] as! String, &settings, inPlace: inPlace)
                expect(item["expect"], in: settings, label)
                // Seçilebilen her seçim geri aynı okunur (Özel seçilemez, yazılınca eski değer kalır).
                if item["choice"] as? String != "custom" {
                    XCTAssertEqual(read(group, settings, inPlace: inPlace), item["choice"] as? String, label + " (geri okuma)")
                }
            }
        }
    }

    func testEverySelectableChoiceReadsBack() {
        for choice in ScreenTextChoice.selectable {
            var settings = UserSettings()
            settings.screenTextChoice = choice
            XCTAssertEqual(settings.screenTextChoice, choice)
        }
        for inPlace in [false, true] {
            for choice in GamePhoneChoice.selectable(inPlaceAvailable: inPlace) {
                for start in GamePhoneChoice.selectable(inPlaceAvailable: inPlace) {
                    var settings = UserSettings()
                    settings.setGamePhoneChoice(start, inPlaceAvailable: inPlace)
                    settings.setGamePhoneChoice(choice, inPlaceAvailable: inPlace)
                    XCTAssertEqual(settings.gamePhoneChoice(inPlaceAvailable: inPlace), choice, "\(start) → \(choice)")
                }
            }
        }
        XCTAssertFalse(GamePhoneChoice.selectable(inPlaceAvailable: false).contains(.inPlace))
        for choice in GamePacksChoice.allCases {
            var settings = UserSettings()
            settings.gamePacksChoice = choice
            XCTAssertEqual(settings.gamePacksChoice, choice)
        }
        for pace in TranslationPace.allCases {
            var settings = UserSettings()
            settings.translationPace = pace
            XCTAssertEqual(TranslationPace.of(settings), pace)
        }
        for mode in NameColorMode.allCases {
            var settings = UserSettings()
            settings.nameColorChoice = mode
            XCTAssertEqual(settings.nameColorChoice, mode)
        }
        for choice in PreviousLinesChoice.allCases {
            for start in PreviousLinesChoice.allCases {
                var settings = UserSettings()
                settings.previousLinesChoice = start
                settings.previousLinesChoice = choice
                XCTAssertEqual(settings.previousLinesChoice, choice, "\(start) → \(choice)")
            }
        }
    }

    func testSections() throws {
        let fixture = try fixture()
        for (legacy, group) in fixture["sections"] as! [String: String] {
            XCTAssertEqual(SettingsGroup.of(legacySection: legacy)?.rawValue, group, legacy)
            XCTAssertEqual(SettingsGroup.of(legacySection: legacy.uppercased())?.rawValue, group, legacy)
        }
        XCTAssertEqual(SettingsGroup.legacySections.count, (fixture["sections"] as! [String: String]).count)
        XCTAssertEqual(SettingsGroup.main.map(\.rawValue), fixture["mainSections"] as! [String])
        XCTAssertNil(SettingsGroup.of(legacySection: "nothing"))
    }

    func testRestoringAdvancedDefaults() throws {
        let table = try fixture()["advancedDefaults"] as! [String: Any]
        let restored = settings(table["from"]).restoringAdvancedDefaults()
        expect(table["expect"], in: restored, "advancedDefaults")
    }

    func testLayoutNoticeIsMissingInOldFilesAndKeptWhenSaved() throws {
        let old = try JSONDecoder().decode(UserSettings.self, from: Data(#"{"autoScreenText": true}"#.utf8))
        XCTAssertFalse(old.settingsLayoutNoticeSeen)
        var seen = old
        seen.settingsLayoutNoticeSeen = true
        XCTAssertTrue(try JSONDecoder().decode(UserSettings.self, from: JSONEncoder().encode(seen)).settingsLayoutNoticeSeen)
    }

    /// Eski sürümün kaydı yüklenir, bütün seçimler okunur, kaydedilir: eski dosyadaki her alan baytı baytına aynı kalır
    /// (eski sürüme dönüş güvenli). Yeni hesaplanan seçimler dosyaya yazılmaz.
    func testLegacyFileRoundTripsUnchanged() throws {
        let table = try fixture()["legacyFile"] as! [String: Any]
        var old = table["fields"] as! [String: Any]
        let mode = old.removeValue(forKey: "nameColorMode") as! String
        // Görünüm alanları (ad rengi, önceki satırlar) `style` içindedir.
        let stack = old.removeValue(forKey: "stackPrevious") as? Bool ?? true
        old["style"] = try JSONSerialization.jsonObject(with: JSONEncoder().encode(
            SubtitleStyle(stackPrevious: stack, nameColorMode: NameColorMode(rawValue: mode)!)))
        let data = try JSONSerialization.data(withJSONObject: old, options: [.sortedKeys])
        let settings = try JSONDecoder().decode(UserSettings.self, from: data)
        for (group, choice) in table["choices"] as! [String: String] {
            XCTAssertEqual(read(group, settings, inPlace: false), choice, group)
        }
        let saved = try JSONSerialization.jsonObject(with: JSONEncoder().encode(settings)) as! [String: Any]
        for (key, value) in old {
            let before = try JSONSerialization.data(withJSONObject: [key: value], options: [.sortedKeys])
            let after = try JSONSerialization.data(withJSONObject: [key: saved[key] as Any], options: [.sortedKeys])
            XCTAssertEqual(String(decoding: after, as: UTF8.self), String(decoding: before, as: UTF8.self), key)
        }
        for computed in ["screenTextChoice", "gamePhoneChoice", "gamePacksChoice", "translationPace", "nameColorChoice", "previousLinesChoice"] {
            XCTAssertNil(saved[computed], computed)
        }
    }
}

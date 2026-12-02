// SPDX-License-Identifier: AGPL-3.0-only

import SwiftUI

// Ayarlar'ın geniş düzeni: menü ve bölüm birlikte pencerede ortalanır, bölüm en çok `settingsColumn` genişler. Sütun
// genişse ilgili kartlar ikişer yan yana durur ve aynı satırdaki kartlar aynı boyda olur; geniş kartın içi iki sütuna
// ayrılır. Sütun daralınca (Windows'ta küçük pencere) hepsi kendiliğinden alt alta iner. Tek sütunlu düzende pencere
// büyüyünce sağ taraf boş kalıyordu (#1617'nin devamı). Windows'ta aynı yapı: Controls/SettingsLayout.cs.

private struct SettingsFullRowKey: LayoutValueKey {
    static let defaultValue = false
}

extension View {
    /// Ayar ızgarasında satırın tamamını kaplar (yanına başka kart konmaz).
    func settingsFullRow(_ on: Bool = true) -> some View { layoutValue(key: SettingsFullRowKey.self, value: on) }
}

/// Kartları ya da "›" satırlarını satırlara dizer: bir satırda en çok `columns` öğe, her öğe en az `minWidth` genişlikte;
/// sığmazsa satırdaki öğe sayısı azalır (en az bir). `.settingsFullRow()` ile işaretli öğe satırın tamamını kaplar, satırda
/// tek kalan öğe de öyle. Aynı satırdaki öğeler satırın en uzunu kadar uzar (kart bunun için `dsCardFillsHeight` okur);
/// içi boş öğe (yüksekliği 0, ör. yapacak işi olmayan bir kart) yer tutmaz.
struct SettingsGrid: Layout {
    var columns = 2
    var minWidth = DS.size("settingsCardMin")
    var spacing = DS.space("l")

    private struct Row {
        var items: [Int]
        var width: CGFloat
        var height: CGFloat
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout Void) -> CGSize {
        let width = proposal.replacingUnspecifiedDimensions().width
        let rows = rows(subviews, width: width)
        let height = rows.reduce(0) { $0 + $1.height } + spacing * CGFloat(max(rows.count - 1, 0))
        return CGSize(width: width, height: height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout Void) {
        var placed = Set<Int>()
        var y = bounds.minY
        for row in rows(subviews, width: bounds.width) {
            for (slot, index) in row.items.enumerated() {
                subviews[index].place(at: CGPoint(x: bounds.minX + CGFloat(slot) * (row.width + spacing), y: y), anchor: .topLeading,
                                      proposal: ProposedViewSize(width: row.width, height: row.height))
                placed.insert(index)
            }
            y += row.height + spacing
        }
        // Boş öğeler sıfır boyla köşeye konur (yerleştirilmeyen öğeyi SwiftUI ortaya koyar).
        for index in subviews.indices where !placed.contains(index) {
            subviews[index].place(at: bounds.origin, anchor: .topLeading, proposal: .zero)
        }
    }

    private func rows(_ subviews: Subviews, width: CGFloat) -> [Row] {
        let fit = Int(((width + spacing) / (minWidth + spacing)).rounded(.down))
        let perRow = max(1, min(columns, fit))
        var rows: [Row] = []
        var current: [Int] = []
        func flush() {
            guard !current.isEmpty else { return }
            let count = CGFloat(current.count)
            let itemWidth = max(0, (width - spacing * (count - 1)) / count)
            let height = current.map { subviews[$0].sizeThatFits(ProposedViewSize(width: itemWidth, height: nil)).height }.max() ?? 0
            rows.append(Row(items: current, width: itemWidth, height: height))
            current = []
        }
        for index in subviews.indices {
            let view = subviews[index]
            guard view.sizeThatFits(ProposedViewSize(width: width, height: nil)).height > 0 else { continue }
            if view[SettingsFullRowKey.self] {
                flush()
                current = [index]
                flush()
            } else {
                current.append(index)
                if current.count == perRow { flush() }
            }
        }
        flush()
        return rows
    }
}

/// Geniş kartın içini iki sütuna ayırır: sol sütun genişliğin `ratio` kadarı. İki sütun da en az `settingsSplitMin`
/// genişlikte kalamıyorsa (yan yana iki kartın içi, dar pencere) sütunlar alt alta durur. `center` ile sütunlar dikeyde
/// ortalanır (başlık solda, denetim sağda). Tam iki öğe alır.
struct SettingsSplit: Layout {
    var ratio: CGFloat = 0.5
    var spacing = DS.space("l")
    var center = false
    var stackedSpacing = DS.unitGap

    private func sideBySide(_ width: CGFloat) -> Bool { width >= DS.size("settingsSplitMin") * 2 + spacing }

    private func widths(_ width: CGFloat) -> (CGFloat, CGFloat) {
        let left = ((width - spacing) * ratio).rounded(.down)
        return (left, max(0, width - spacing - left))
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout Void) -> CGSize {
        let width = proposal.replacingUnspecifiedDimensions().width
        guard subviews.count == 2, sideBySide(width) else {
            var height: CGFloat = 0
            var count = 0
            for view in subviews {
                let h = view.sizeThatFits(ProposedViewSize(width: width, height: nil)).height
                guard h > 0 else { continue }
                height += h + (count > 0 ? stackedSpacing : 0)
                count += 1
            }
            return CGSize(width: width, height: height)
        }
        let (left, right) = widths(width)
        let height = max(subviews[0].sizeThatFits(ProposedViewSize(width: left, height: nil)).height,
                         subviews[1].sizeThatFits(ProposedViewSize(width: right, height: nil)).height)
        return CGSize(width: width, height: height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout Void) {
        guard subviews.count == 2, sideBySide(bounds.width) else {
            var y = bounds.minY
            var count = 0
            for view in subviews {
                let h = view.sizeThatFits(ProposedViewSize(width: bounds.width, height: nil)).height
                if h > 0, count > 0 { y += stackedSpacing }
                view.place(at: CGPoint(x: bounds.minX, y: y), anchor: .topLeading, proposal: ProposedViewSize(width: bounds.width, height: h))
                if h > 0 {
                    y += h
                    count += 1
                }
            }
            return
        }
        let (left, right) = widths(bounds.width)
        for (index, width) in [(0, left), (1, right)] {
            let view = subviews[index]
            let h = view.sizeThatFits(ProposedViewSize(width: width, height: nil)).height
            let x = bounds.minX + (index == 0 ? 0 : left + spacing)
            let y = center ? bounds.minY + (bounds.height - h) / 2 : bounds.minY
            view.place(at: CGPoint(x: x, y: y), anchor: .topLeading, proposal: ProposedViewSize(width: width, height: h))
        }
    }
}

/// Tek denetimli kart: geniş kartta solda başlık ve açıklama, sağda denetim; dar kartta alt alta.
struct SettingsCompactRow<Control: View>: View {
    let title: LocalizedStringKey
    var hint: LocalizedStringKey?
    var titleFont: Font = .dsCardTitle
    @ViewBuilder var control: Control

    var body: some View {
        SettingsSplit(ratio: 1.0 / 3, center: true, stackedSpacing: DS.space("s")) {
            VStack(alignment: .leading, spacing: DS.unitHintGap) {
                Text(title).font(titleFont).foregroundStyle(Color.dsText)
                    .fixedSize(horizontal: false, vertical: true)
                    .accessibilityAddTraits(.isHeader)
                if let hint { Text(hint).dsMuted() }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            control
        }
    }
}

/// Bölümün kartları: geniş sütunda ikişer yan yana (aynı satırdakiler aynı boyda), dar sütunda alt alta.
struct SettingsCards<Content: View>: View {
    @ViewBuilder var content: Content

    var body: some View {
        SettingsGrid { content }
            .environment(\.dsCardFillsHeight, true)
    }
}

/// Kartın içindeki "›" satırları ve seçenekler: sığdığı kadar yan yana (en çok `columns`), satırdakiler aynı boyda.
struct SettingsRows<Content: View>: View {
    var columns = 2
    @ViewBuilder var content: Content

    var body: some View {
        SettingsGrid(columns: columns, minWidth: DS.size("settingsRowMin"), spacing: DS.space("xs")) { content }
            .environment(\.dsCardFillsHeight, true)
    }
}

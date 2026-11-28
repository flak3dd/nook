import SwiftUI

extension Font {
    /// A system text style near `size`, so macOS text-size settings can scale it.
    static func nook(size: CGFloat, weight: Font.Weight = .regular, design: Font.Design = .default) -> Font {
        let style: Font.TextStyle
        switch size {
        case ..<11: style = .caption2
        case ..<12.5: style = .caption
        case ..<14: style = .callout
        case ..<17: style = .body
        case ..<20: style = .title3
        case ..<24: style = .title2
        default: style = .title
        }
        return .system(style, design: design, weight: weight)
    }
}

extension View {
    @ViewBuilder
    func nookControl(_ label: String, hint: String? = nil) -> some View {
        if let hint {
            self.accessibilityLabel(label).accessibilityHint(hint).frame(minWidth: 32, minHeight: 32)
        } else {
            self.accessibilityLabel(label).frame(minWidth: 32, minHeight: 32)
        }
    }
}

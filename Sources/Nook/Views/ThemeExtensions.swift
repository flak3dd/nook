import AppKit
import NookCore
import SwiftUI

extension Color {
    init(pastel: PastelColor) {
        self.init(.sRGB, red: pastel.red, green: pastel.green, blue: pastel.blue, opacity: pastel.alpha)
    }

    /// High-contrast opaque foreground ink for solid `palette.accent` surfaces across both Light and Dark themes.
    static func nookOnAccent(for palette: PastelPalette) -> Color {
        if palette.isDark {
            let bg = palette.windowBackground
            return Color(.sRGB, red: bg.red, green: bg.green, blue: bg.blue, opacity: 1.0)
        }
        return Color.white
    }
}

extension NSColor {
    convenience init(pastel: PastelColor) {
        self.init(srgbRed: pastel.red, green: pastel.green, blue: pastel.blue, alpha: pastel.alpha)
    }
}

/// Native AppKit vibrancy backdrop layered behind translucent pastel surfaces.
struct VisualEffectView: NSViewRepresentable {
    var material: NSVisualEffectView.Material = .hudWindow
    var blendingMode: NSVisualEffectView.BlendingMode = .behindWindow

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = blendingMode
        view.state = .active
        view.isEmphasized = true
        return view
    }

    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {
        nsView.material = material
        nsView.blendingMode = blendingMode
    }
}

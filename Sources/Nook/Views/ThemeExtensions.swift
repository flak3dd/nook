import AppKit
import NookCore
import SwiftUI

extension Color {
    init(pastel: PastelColor) {
        self.init(.sRGB, red: pastel.red, green: pastel.green, blue: pastel.blue, opacity: pastel.alpha)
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

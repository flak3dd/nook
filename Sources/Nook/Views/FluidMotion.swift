import AppKit
import NookCore
import SwiftUI

/// Centralized, interruptible spring curves and Reduce-Motion-aware helpers for Nook's macOS UI.
enum NookMotion {
    /// Crisp, responsive spring for presses, focus rings, and icon state changes.
    static let snappy = Animation.spring(response: 0.22, dampingFraction: 0.82)
    /// Fluid spring for sliding selection pills, folder disclosure, overlays, and theme crossfades.
    static let smooth = Animation.spring(response: 0.30, dampingFraction: 0.86)
    /// Playful, controlled pop for copy confirmations, pins, and toggle feedback.
    static let bouncy = Animation.spring(response: 0.28, dampingFraction: 0.68)
    /// Subtle ease for hover tint and ambient borders.
    static let gentle = Animation.easeOut(duration: 0.14)

    static func resolve(_ animation: Animation, reduceMotion: Bool) -> Animation {
        reduceMotion ? .easeOut(duration: 0.08) : animation
    }
}

/// Tactile desktop button style with smooth hover brightness/lift, subtle press compression, and Reduce-Motion awareness.
struct NookTactileButtonStyle: ButtonStyle {
    var pressedScale: CGFloat = 0.955
    var hoverScale: CGFloat = 1.02
    var hoverLift: CGFloat = 0
    var cornerRadius: CGFloat = 8

    func makeBody(configuration: Configuration) -> some View {
        NookTactileButtonBody(
            configuration: configuration,
            pressedScale: pressedScale,
            hoverScale: hoverScale,
            hoverLift: hoverLift,
            cornerRadius: cornerRadius
        )
    }

    private struct NookTactileButtonBody: View {
        let configuration: Configuration
        let pressedScale: CGFloat
        let hoverScale: CGFloat
        let hoverLift: CGFloat
        let cornerRadius: CGFloat

        @Environment(\.accessibilityReduceMotion) private var reduceMotion
        @Environment(\.isEnabled) private var isEnabled
        @State private var isHovered = false

        private var effectiveScale: CGFloat {
            guard isEnabled, !reduceMotion else { return 1.0 }
            if configuration.isPressed { return pressedScale }
            return isHovered ? hoverScale : 1.0
        }

        private var effectiveOffsetY: CGFloat {
            guard isEnabled, !reduceMotion else { return 0 }
            if configuration.isPressed { return 0.5 }
            return isHovered ? hoverLift : 0
        }

        var body: some View {
            configuration.label
                .brightness(isEnabled ? (configuration.isPressed ? -0.025 : (isHovered ? 0.025 : 0)) : 0)
                .scaleEffect(effectiveScale)
                .offset(y: effectiveOffsetY)
                .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: configuration.isPressed)
                .animation(NookMotion.resolve(NookMotion.gentle, reduceMotion: reduceMotion), value: isHovered)
                .onHover { hovering in
                    isHovered = hovering
                }
        }
    }
}

extension ButtonStyle where Self == NookTactileButtonStyle {
    /// Standard pill/icon tactile spring press with subtle hover scale.
    static var nookTactile: NookTactileButtonStyle {
        NookTactileButtonStyle(pressedScale: 0.955, hoverScale: 1.02, hoverLift: 0)
    }

    /// Subtle tactile press for full-width cards (sidebar notes, finding rows) without shifting layout.
    static var nookCard: NookTactileButtonStyle {
        NookTactileButtonStyle(pressedScale: 0.985, hoverScale: 1.0, hoverLift: 0)
    }

    /// Floating dock chip style with gentle hover lift.
    static var nookDockChip: NookTactileButtonStyle {
        NookTactileButtonStyle(pressedScale: 0.96, hoverScale: 1.015, hoverLift: -1.5)
    }
}

/// Smooth animated accent ring and ambient glow when a text field or container has keyboard focus.
struct NookFocusGlowModifier: ViewModifier {
    let isFocused: Bool
    let palette: PastelPalette
    var cornerRadius: CGFloat = 9

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        content
            .overlay(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .stroke(
                        Color(pastel: isFocused ? palette.accent : palette.border)
                            .opacity(isFocused ? 0.9 : 0.75),
                        lineWidth: isFocused ? 1.4 : 1.0
                    )
            )
            .shadow(
                color: Color(pastel: palette.accent).opacity(isFocused ? (palette.isDark ? 0.28 : 0.16) : 0),
                radius: isFocused ? 6 : 0,
                x: 0,
                y: 0
            )
            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: isFocused)
    }
}

extension View {
    func nookFocusGlow(isFocused: Bool, palette: PastelPalette, cornerRadius: CGFloat = 9) -> some View {
        modifier(NookFocusGlowModifier(isFocused: isFocused, palette: palette, cornerRadius: cornerRadius))
    }
}

/// Tactile damped horizontal micro-shake for authentication failures (e.g., wrong master passphrase).
struct NookShakeEffect: GeometryEffect {
    var amplitude: CGFloat = 7
    var shakesPerUnit: CGFloat = 3
    var animatableData: CGFloat

    func effectValue(size: CGSize) -> ProjectionTransform {
        let translation = amplitude * sin(animatableData * .pi * shakesPerUnit)
        return ProjectionTransform(CGAffineTransform(translationX: translation, y: 0))
    }
}

/// Soft breathing status indicator dot used while probing endpoint health.
struct NookBreathingDot: View {
    let color: Color
    var size: CGFloat = 6.5

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var pulsing = false

    var body: some View {
        ZStack {
            if !reduceMotion {
                Circle()
                    .fill(color.opacity(0.45))
                    .frame(width: size, height: size)
                    .scaleEffect(pulsing ? 2.15 : 1.0)
                    .opacity(pulsing ? 0.0 : 0.75)
            }
            Circle()
                .fill(color)
                .frame(width: size, height: size)
        }
        .frame(width: size, height: size)
        .onAppear {
            guard !reduceMotion else { return }
            withAnimation(.easeOut(duration: 1.05).repeatForever(autoreverses: false)) {
                pulsing = true
            }
        }
    }
}

import Foundation

/// Portable sRGB color representation kept in `NookCore` independent of UI frameworks.
public struct PastelColor: Equatable, Hashable, Codable, Sendable {
    public let red: Double
    public let green: Double
    public let blue: Double
    public let alpha: Double

    public init(hex: UInt32, alpha: Double = 1.0) {
        self.red = Double((hex >> 16) & 0xFF) / 255.0
        self.green = Double((hex >> 8) & 0xFF) / 255.0
        self.blue = Double(hex & 0xFF) / 255.0
        self.alpha = alpha
    }

    public init(red: Double, green: Double, blue: Double, alpha: Double = 1.0) {
        self.red = red
        self.green = green
        self.blue = blue
        self.alpha = alpha
    }

    /// WCAG 2.2 relative luminance for this sRGB color (ignoring alpha).
    public var relativeLuminance: Double {
        func linearize(_ channel: Double) -> Double {
            channel <= 0.03928 ? channel / 12.92 : pow((channel + 0.055) / 1.055, 2.4)
        }
        return 0.2126 * linearize(red) + 0.7152 * linearize(green) + 0.0722 * linearize(blue)
    }

    /// Returns this color alpha-composited over an opaque background color.
    public func composited(over background: PastelColor) -> PastelColor {
        let a = max(0, min(1, alpha))
        return PastelColor(
            red: red * a + background.red * (1 - a),
            green: green * a + background.green * (1 - a),
            blue: blue * a + background.blue * (1 - a),
            alpha: 1.0
        )
    }

    /// WCAG 2.2 contrast ratio between this foreground color and a background color (`1.0` to `21.0`).
    public func contrastRatio(against background: PastelColor) -> Double {
        let fg = alpha < 1.0 ? composited(over: background) : self
        let l1 = max(fg.relativeLuminance, background.relativeLuminance)
        let l2 = min(fg.relativeLuminance, background.relativeLuminance)
        return (l1 + 0.05) / (l2 + 0.05)
    }
}

/// Complete pastel visual token set for window surfaces, cards, ink, and accents.
public struct PastelPalette: Equatable, Sendable {
    public let windowBackground: PastelColor
    public let headerBackground: PastelColor
    public let sidebarBackground: PastelColor
    public let editorBackground: PastelColor
    public let selectedCard: PastelColor
    public let idleCard: PastelColor
    public let secretRowBackground: PastelColor
    public let border: PastelColor
    public let primaryInk: PastelColor
    public let secondaryInk: PastelColor
    public let accent: PastelColor
    public let accentSoft: PastelColor
    public let swatch: PastelColor
    public let isDark: Bool

    public init(
        windowBackground: PastelColor,
        headerBackground: PastelColor,
        sidebarBackground: PastelColor,
        editorBackground: PastelColor,
        selectedCard: PastelColor,
        idleCard: PastelColor,
        secretRowBackground: PastelColor,
        border: PastelColor,
        primaryInk: PastelColor,
        secondaryInk: PastelColor,
        accent: PastelColor,
        accentSoft: PastelColor,
        swatch: PastelColor,
        isDark: Bool = false
    ) {
        self.windowBackground = windowBackground
        self.headerBackground = headerBackground
        self.sidebarBackground = sidebarBackground
        self.editorBackground = editorBackground
        self.selectedCard = selectedCard
        self.idleCard = idleCard
        self.secretRowBackground = secretRowBackground
        self.border = border
        self.primaryInk = primaryInk
        self.secondaryInk = secondaryInk
        self.accent = accent
        self.accentSoft = accentSoft
        self.swatch = swatch
        self.isDark = isDark
    }
}

/// Curated light and dark pastel themes selectable by the user.
public enum PastelTheme: String, Codable, CaseIterable, Identifiable, Sendable {
    case sakura
    case matcha
    case lavender
    case buttercream
    case skySorbet
    case midnightSakura
    case espressoMatcha
    case twilightLavender
    case slateSky

    public var id: String { rawValue }

    public static var lightThemes: [PastelTheme] {
        [.sakura, .matcha, .lavender, .buttercream, .skySorbet]
    }

    public static var darkThemes: [PastelTheme] {
        [.midnightSakura, .espressoMatcha, .twilightLavender, .slateSky]
    }

    public var isDark: Bool {
        switch self {
        case .midnightSakura, .espressoMatcha, .twilightLavender, .slateSky: return true
        default: return false
        }
    }

    public var darkCounterpart: PastelTheme {
        switch self {
        case .sakura, .midnightSakura: return .midnightSakura
        case .matcha, .buttercream, .espressoMatcha: return .espressoMatcha
        case .lavender, .twilightLavender: return .twilightLavender
        case .skySorbet, .slateSky: return .slateSky
        }
    }

    public var lightCounterpart: PastelTheme {
        switch self {
        case .sakura, .midnightSakura: return .sakura
        case .matcha, .espressoMatcha: return .matcha
        case .lavender, .twilightLavender: return .lavender
        case .buttercream: return .buttercream
        case .skySorbet, .slateSky: return .skySorbet
        }
    }

    /// Resolves light/dark pastel counterpart when automatic system appearance switching is enabled.
    public func resolved(forSystemDark isSystemDark: Bool, followSystem: Bool) -> PastelTheme {
        guard followSystem else { return self }
        return isSystemDark ? darkCounterpart : lightCounterpart
    }

    public var displayName: String {
        switch self {
        case .sakura: return "Sakura Blush"
        case .matcha: return "Matcha Mist"
        case .lavender: return "Lavender Cloud"
        case .buttercream: return "Buttercream"
        case .skySorbet: return "Sky Sorbet"
        case .midnightSakura: return "Midnight Sakura"
        case .espressoMatcha: return "Espresso Matcha"
        case .twilightLavender: return "Twilight Lavender"
        case .slateSky: return "Slate Sky"
        }
    }

    public var palette: PastelPalette {
        switch self {
        case .sakura:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xFCF9FA, alpha: 0.96),
                headerBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0xF8F1F4, alpha: 0.9),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                selectedCard: PastelColor(hex: 0xF4E7ED),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.9),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.96),
                border: PastelColor(hex: 0xDDD1D7),
                primaryInk: PastelColor(hex: 0x28242B),
                secondaryInk: PastelColor(hex: 0x625761),
                accent: PastelColor(hex: 0x852E53),
                accentSoft: PastelColor(hex: 0xF4E7ED),
                swatch: PastelColor(hex: 0x852E53)
            )
        case .matcha:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xF3FBF6, alpha: 0.96),
                headerBackground: PastelColor(hex: 0xEBF8F0, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0xECF9F1, alpha: 0.90),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                selectedCard: PastelColor(hex: 0xDCF5E5),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.90),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.96),
                border: PastelColor(hex: 0xBBE3CA),
                primaryInk: PastelColor(hex: 0x1E2923),
                secondaryInk: PastelColor(hex: 0x4E6156),
                accent: PastelColor(hex: 0x1F6E43),
                accentSoft: PastelColor(hex: 0xDFF5E8),
                swatch: PastelColor(hex: 0x1F6E43)
            )
        case .lavender:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xF7F5FF, alpha: 0.96),
                headerBackground: PastelColor(hex: 0xF1EDFF, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0xF1EEFF, alpha: 0.90),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                selectedCard: PastelColor(hex: 0xE6DFFF),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.90),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.96),
                border: PastelColor(hex: 0xCFC3F7),
                primaryInk: PastelColor(hex: 0x232033),
                secondaryInk: PastelColor(hex: 0x56516F),
                accent: PastelColor(hex: 0x5E3BB5),
                accentSoft: PastelColor(hex: 0xEAE3FE),
                swatch: PastelColor(hex: 0x5E3BB5)
            )
        case .buttercream:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xFFFDF3, alpha: 0.96),
                headerBackground: PastelColor(hex: 0xFEF8E2, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0xFEF9E7, alpha: 0.90),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                selectedCard: PastelColor(hex: 0xFCEFC4),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.90),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.96),
                border: PastelColor(hex: 0xE8CF84),
                primaryInk: PastelColor(hex: 0x2B251A),
                secondaryInk: PastelColor(hex: 0x625843),
                accent: PastelColor(hex: 0x8A5208),
                accentSoft: PastelColor(hex: 0xFDF0C9),
                swatch: PastelColor(hex: 0x8A5208)
            )
        case .skySorbet:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xF3FAFF, alpha: 0.96),
                headerBackground: PastelColor(hex: 0xEBF6FE, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0xECF7FE, alpha: 0.90),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                selectedCard: PastelColor(hex: 0xD9EEFD),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.90),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.96),
                border: PastelColor(hex: 0xB8DCFA),
                primaryInk: PastelColor(hex: 0x1D2630),
                secondaryInk: PastelColor(hex: 0x4B5D70),
                accent: PastelColor(hex: 0x166296),
                accentSoft: PastelColor(hex: 0xE1F2FE),
                swatch: PastelColor(hex: 0x166296)
            )
        case .midnightSakura:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0x19151B, alpha: 0.96),
                headerBackground: PastelColor(hex: 0x241D25, alpha: 0.94),
                sidebarBackground: PastelColor(hex: 0x201A21, alpha: 0.94),
                editorBackground: PastelColor(hex: 0x241D25, alpha: 0.94),
                selectedCard: PastelColor(hex: 0x5A2940),
                idleCard: PastelColor(hex: 0x30252F, alpha: 0.9),
                secretRowBackground: PastelColor(hex: 0x30252F, alpha: 0.96),
                border: PastelColor(hex: 0x705965),
                primaryInk: PastelColor(hex: 0xF6EEF2),
                secondaryInk: PastelColor(hex: 0xD0C1CB),
                accent: PastelColor(hex: 0xF3A7C6),
                accentSoft: PastelColor(hex: 0x5A2940),
                swatch: PastelColor(hex: 0xF3A7C6),
                isDark: true
            )
        case .espressoMatcha:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0x151D19, alpha: 0.96),
                headerBackground: PastelColor(hex: 0x1C2721, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0x18221D, alpha: 0.85),
                editorBackground: PastelColor(hex: 0x131A17, alpha: 0.92),
                selectedCard: PastelColor(hex: 0x243B2E),
                idleCard: PastelColor(hex: 0x1F2B24, alpha: 0.88),
                secretRowBackground: PastelColor(hex: 0x1C2821, alpha: 0.96),
                border: PastelColor(hex: 0x334D3E),
                primaryInk: PastelColor(hex: 0xEBF6EF),
                secondaryInk: PastelColor(hex: 0x9FB8A8),
                accent: PastelColor(hex: 0x7ED4A3),
                accentSoft: PastelColor(hex: 0x213E2E),
                swatch: PastelColor(hex: 0x4B996E),
                isDark: true
            )
        case .twilightLavender:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0x181624, alpha: 0.96),
                headerBackground: PastelColor(hex: 0x211E31, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0x1D1A2B, alpha: 0.85),
                editorBackground: PastelColor(hex: 0x151320, alpha: 0.92),
                selectedCard: PastelColor(hex: 0x322B50),
                idleCard: PastelColor(hex: 0x252137, alpha: 0.88),
                secretRowBackground: PastelColor(hex: 0x211E32, alpha: 0.96),
                border: PastelColor(hex: 0x463E6B),
                primaryInk: PastelColor(hex: 0xF0EDFA),
                secondaryInk: PastelColor(hex: 0xAEA7C9),
                accent: PastelColor(hex: 0xB9A3FA),
                accentSoft: PastelColor(hex: 0x332B52),
                swatch: PastelColor(hex: 0x7E69C9),
                isDark: true
            )
        case .slateSky:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0x141B23, alpha: 0.96),
                headerBackground: PastelColor(hex: 0x1B2530, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0x18212B, alpha: 0.85),
                editorBackground: PastelColor(hex: 0x121820, alpha: 0.92),
                selectedCard: PastelColor(hex: 0x23384D),
                idleCard: PastelColor(hex: 0x1E2A36, alpha: 0.88),
                secretRowBackground: PastelColor(hex: 0x1B2632, alpha: 0.96),
                border: PastelColor(hex: 0x334A61),
                primaryInk: PastelColor(hex: 0xEAF3FB),
                secondaryInk: PastelColor(hex: 0x9CB2C9),
                accent: PastelColor(hex: 0x7EC4F8),
                accentSoft: PastelColor(hex: 0x203950),
                swatch: PastelColor(hex: 0x4E8FC2),
                isDark: true
            )
        }
    }
}

/// Pastel dot and badge colors per note category.
public struct CategoryVisualStyle: Sendable {
    public let dot: PastelColor
    public let badgeBackground: PastelColor
}

public extension NoteCategory {
    var pastelStyle: CategoryVisualStyle {
        switch self {
        case .login:
            return CategoryVisualStyle(dot: PastelColor(hex: 0xE66A9E), badgeBackground: PastelColor(hex: 0xFCE3EE))
        case .apiKey:
            return CategoryVisualStyle(dot: PastelColor(hex: 0x3BAE72), badgeBackground: PastelColor(hex: 0xDCF5E7))
        case .secret:
            return CategoryVisualStyle(dot: PastelColor(hex: 0x8667D9), badgeBackground: PastelColor(hex: 0xEAE3FE))
        case .server:
            return CategoryVisualStyle(dot: PastelColor(hex: 0x3D9BE0), badgeBackground: PastelColor(hex: 0xDCF0FD))
        case .finance:
            return CategoryVisualStyle(dot: PastelColor(hex: 0xE88B5A), badgeBackground: PastelColor(hex: 0xFDE9DD))
        case .note:
            return CategoryVisualStyle(dot: PastelColor(hex: 0xD4A12A), badgeBackground: PastelColor(hex: 0xFCF1CC))
        }
    }
}

/// Pastel color tokens applied to a color-coded Quick Launch dock button.
public struct QuickLaunchColorStyle: Equatable, Sendable {
    public let background: PastelColor
    public let hoverBackground: PastelColor
    public let border: PastelColor
    public let ink: PastelColor
    public let accent: PastelColor
    public let swatch: PastelColor

    public init(
        background: PastelColor,
        hoverBackground: PastelColor,
        border: PastelColor,
        ink: PastelColor,
        accent: PastelColor,
        swatch: PastelColor
    ) {
        self.background = background
        self.hoverBackground = hoverBackground
        self.border = border
        self.ink = ink
        self.accent = accent
        self.swatch = swatch
    }
}

public extension QuickLaunchColor {
    var visualStyle: QuickLaunchColorStyle {
        switch self {
        case .rose:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xFDE2EA),
                hoverBackground: PastelColor(hex: 0xFAD0DE),
                border: PastelColor(hex: 0xEE9EB8),
                ink: PastelColor(hex: 0x7A1C3E),
                accent: PastelColor(hex: 0xD6336C),
                swatch: PastelColor(hex: 0xF48FB1)
            )
        case .peach:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xFEEBD9),
                hoverBackground: PastelColor(hex: 0xFCDAC0),
                border: PastelColor(hex: 0xF1B484),
                ink: PastelColor(hex: 0x7D380E),
                accent: PastelColor(hex: 0xD96820),
                swatch: PastelColor(hex: 0xF8AD78)
            )
        case .butter:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xFDF4CE),
                hoverBackground: PastelColor(hex: 0xFBE9A8),
                border: PastelColor(hex: 0xE6C869),
                ink: PastelColor(hex: 0x6B4B0A),
                accent: PastelColor(hex: 0xC28D14),
                swatch: PastelColor(hex: 0xF3D46B)
            )
        case .mint:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xDCF5E6),
                hoverBackground: PastelColor(hex: 0xC5ECD5),
                border: PastelColor(hex: 0x8BD4AA),
                ink: PastelColor(hex: 0x165232),
                accent: PastelColor(hex: 0x268C55),
                swatch: PastelColor(hex: 0x7ED4A3)
            )
        case .sky:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xDCEFFD),
                hoverBackground: PastelColor(hex: 0xC3E3FC),
                border: PastelColor(hex: 0x89C2F3),
                ink: PastelColor(hex: 0x144978),
                accent: PastelColor(hex: 0x1F75C2),
                swatch: PastelColor(hex: 0x7EC1F8)
            )
        case .lavender:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xEAE3FE),
                hoverBackground: PastelColor(hex: 0xDCD1FD),
                border: PastelColor(hex: 0xB59FF5),
                ink: PastelColor(hex: 0x432487),
                accent: PastelColor(hex: 0x6E46C9),
                swatch: PastelColor(hex: 0xB39BF7)
            )
        case .teal:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xD9F4F2),
                hoverBackground: PastelColor(hex: 0xC0ECE9),
                border: PastelColor(hex: 0x7FD0CB),
                ink: PastelColor(hex: 0x104E4B),
                accent: PastelColor(hex: 0x1B8A84),
                swatch: PastelColor(hex: 0x72CEC8)
            )
        case .slate:
            return QuickLaunchColorStyle(
                background: PastelColor(hex: 0xECEEF3),
                hoverBackground: PastelColor(hex: 0xDDE1EA),
                border: PastelColor(hex: 0xB8C0D0),
                ink: PastelColor(hex: 0x2E3748),
                accent: PastelColor(hex: 0x58657D),
                swatch: PastelColor(hex: 0xAEB8CB)
            )
        }
    }
}

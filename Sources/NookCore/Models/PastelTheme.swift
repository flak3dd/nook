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
                windowBackground: PastelColor(hex: 0xFFF6F9, alpha: 0.94),
                headerBackground: PastelColor(hex: 0xFFECF2, alpha: 0.85),
                sidebarBackground: PastelColor(hex: 0xFFF1F5, alpha: 0.65),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.72),
                selectedCard: PastelColor(hex: 0xFDE2EC),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.68),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                border: PastelColor(hex: 0xF3C5D5),
                primaryInk: PastelColor(hex: 0x24202E),
                secondaryInk: PastelColor(hex: 0x615A70),
                accent: PastelColor(hex: 0xC23B72),
                accentSoft: PastelColor(hex: 0xFCE0EB),
                swatch: PastelColor(hex: 0xFAD1E0)
            )
        case .matcha:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xF3FBF6, alpha: 0.94),
                headerBackground: PastelColor(hex: 0xE7F7ED, alpha: 0.85),
                sidebarBackground: PastelColor(hex: 0xECF9F1, alpha: 0.65),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.72),
                selectedCard: PastelColor(hex: 0xDCF5E5),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.68),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                border: PastelColor(hex: 0xBBE3CA),
                primaryInk: PastelColor(hex: 0x1E2923),
                secondaryInk: PastelColor(hex: 0x55685D),
                accent: PastelColor(hex: 0x2B8253),
                accentSoft: PastelColor(hex: 0xD7F2E2),
                swatch: PastelColor(hex: 0xC8EDD6)
            )
        case .lavender:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xF7F5FF, alpha: 0.94),
                headerBackground: PastelColor(hex: 0xEEE9FF, alpha: 0.85),
                sidebarBackground: PastelColor(hex: 0xF1EEFF, alpha: 0.65),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.72),
                selectedCard: PastelColor(hex: 0xE6DFFF),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.68),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                border: PastelColor(hex: 0xCFC3F7),
                primaryInk: PastelColor(hex: 0x232033),
                secondaryInk: PastelColor(hex: 0x5D5876),
                accent: PastelColor(hex: 0x6B46C1),
                accentSoft: PastelColor(hex: 0xE7E0FE),
                swatch: PastelColor(hex: 0xDDD3FE)
            )
        case .buttercream:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xFFFDF3, alpha: 0.94),
                headerBackground: PastelColor(hex: 0xFDF6DC, alpha: 0.85),
                sidebarBackground: PastelColor(hex: 0xFEF9E7, alpha: 0.65),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.72),
                selectedCard: PastelColor(hex: 0xFCEFC4),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.68),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                border: PastelColor(hex: 0xEFDA9A),
                primaryInk: PastelColor(hex: 0x2B251A),
                secondaryInk: PastelColor(hex: 0x6B614C),
                accent: PastelColor(hex: 0xB77318),
                accentSoft: PastelColor(hex: 0xFBECC0),
                swatch: PastelColor(hex: 0xFAE7B2)
            )
        case .skySorbet:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0xF3FAFF, alpha: 0.94),
                headerBackground: PastelColor(hex: 0xE6F4FE, alpha: 0.85),
                sidebarBackground: PastelColor(hex: 0xECF7FE, alpha: 0.65),
                editorBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.72),
                selectedCard: PastelColor(hex: 0xD9EEFD),
                idleCard: PastelColor(hex: 0xFFFFFF, alpha: 0.68),
                secretRowBackground: PastelColor(hex: 0xFFFFFF, alpha: 0.94),
                border: PastelColor(hex: 0xB8DCFA),
                primaryInk: PastelColor(hex: 0x1D2630),
                secondaryInk: PastelColor(hex: 0x536578),
                accent: PastelColor(hex: 0x1E78B4),
                accentSoft: PastelColor(hex: 0xD9EEFC),
                swatch: PastelColor(hex: 0xC6E6FC)
            )
        case .midnightSakura:
            return PastelPalette(
                windowBackground: PastelColor(hex: 0x1D1621, alpha: 0.96),
                headerBackground: PastelColor(hex: 0x261D2B, alpha: 0.92),
                sidebarBackground: PastelColor(hex: 0x221A27, alpha: 0.85),
                editorBackground: PastelColor(hex: 0x1A141E, alpha: 0.92),
                selectedCard: PastelColor(hex: 0x3D2638),
                idleCard: PastelColor(hex: 0x2B2131, alpha: 0.88),
                secretRowBackground: PastelColor(hex: 0x261D2C, alpha: 0.96),
                border: PastelColor(hex: 0x54384E),
                primaryInk: PastelColor(hex: 0xF7ECF0),
                secondaryInk: PastelColor(hex: 0xBFA9B5),
                accent: PastelColor(hex: 0xF48FB1),
                accentSoft: PastelColor(hex: 0x452437),
                swatch: PastelColor(hex: 0xC25982),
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

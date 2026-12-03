using System.Text.Json.Serialization;

namespace Nook.Core.Models;

public readonly record struct PastelColor(byte R, byte G, byte B, byte A = 255)
{
    public static PastelColor FromHex(uint hex, double alpha = 1.0) => new(
        (byte)((hex >> 16) & 0xFF),
        (byte)((hex >> 8) & 0xFF),
        (byte)(hex & 0xFF),
        (byte)Math.Clamp((int)Math.Round(alpha * 255.0), 0, 255)
    );

    public PastelColor CompositeOver(PastelColor background)
    {
        if (A == 255) return this;
        var alpha = A / 255.0;
        var inv = 1.0 - alpha;
        return new PastelColor(
            (byte)Math.Clamp((int)Math.Round(R * alpha + background.R * inv), 0, 255),
            (byte)Math.Clamp((int)Math.Round(G * alpha + background.G * inv), 0, 255),
            (byte)Math.Clamp((int)Math.Round(B * alpha + background.B * inv), 0, 255),
            255);
    }

    public double RelativeLuminance()
    {
        static double Linearize(byte channel)
        {
            var s = channel / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linearize(R) + 0.7152 * Linearize(G) + 0.0722 * Linearize(B);
    }

    public static double ContrastRatio(PastelColor foreground, PastelColor background)
    {
        var fg = foreground.A < 255 ? foreground.CompositeOver(background) : foreground;
        var l1 = fg.RelativeLuminance();
        var l2 = background.RelativeLuminance();
        var hi = Math.Max(l1, l2);
        var lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }
}

public sealed record PastelPalette(
    PastelColor WindowBackground,
    PastelColor HeaderBackground,
    PastelColor SidebarBackground,
    PastelColor EditorBackground,
    PastelColor SelectedCard,
    PastelColor IdleCard,
    PastelColor SecretRowBackground,
    PastelColor Border,
    PastelColor PrimaryInk,
    PastelColor SecondaryInk,
    PastelColor Accent,
    PastelColor AccentSoft,
    PastelColor Swatch
);

[JsonConverter(typeof(JsonStringEnumConverter<PastelTheme>))]
public enum PastelTheme
{
    [JsonStringEnumMemberName("sakura")] Sakura,
    [JsonStringEnumMemberName("matcha")] Matcha,
    [JsonStringEnumMemberName("lavender")] Lavender,
    [JsonStringEnumMemberName("buttercream")] Buttercream,
    [JsonStringEnumMemberName("skySorbet")] SkySorbet,
    [JsonStringEnumMemberName("midnightSakura")] MidnightSakura,
    [JsonStringEnumMemberName("espressoMatcha")] EspressoMatcha,
    [JsonStringEnumMemberName("twilightLavender")] TwilightLavender,
    [JsonStringEnumMemberName("slateSky")] SlateSky
}

public static class PastelThemeExtensions
{
    public static readonly PastelTheme[] LightThemes =
    [
        PastelTheme.Sakura, PastelTheme.Matcha, PastelTheme.Lavender, PastelTheme.Buttercream, PastelTheme.SkySorbet
    ];

    public static readonly PastelTheme[] DarkThemes =
    [
        PastelTheme.MidnightSakura, PastelTheme.EspressoMatcha, PastelTheme.TwilightLavender, PastelTheme.SlateSky
    ];

    public static bool IsDark(this PastelTheme theme) => theme is
        PastelTheme.MidnightSakura or PastelTheme.EspressoMatcha or PastelTheme.TwilightLavender or PastelTheme.SlateSky;

    public static PastelTheme DarkCounterpart(this PastelTheme theme) => theme switch
    {
        PastelTheme.Sakura or PastelTheme.MidnightSakura => PastelTheme.MidnightSakura,
        PastelTheme.Matcha or PastelTheme.Buttercream or PastelTheme.EspressoMatcha => PastelTheme.EspressoMatcha,
        PastelTheme.Lavender or PastelTheme.TwilightLavender => PastelTheme.TwilightLavender,
        PastelTheme.SkySorbet or PastelTheme.SlateSky => PastelTheme.SlateSky,
        _ => PastelTheme.MidnightSakura
    };

    public static PastelTheme LightCounterpart(this PastelTheme theme) => theme switch
    {
        PastelTheme.Sakura or PastelTheme.MidnightSakura => PastelTheme.Sakura,
        PastelTheme.Matcha or PastelTheme.EspressoMatcha => PastelTheme.Matcha,
        PastelTheme.Lavender or PastelTheme.TwilightLavender => PastelTheme.Lavender,
        PastelTheme.Buttercream => PastelTheme.Buttercream,
        PastelTheme.SkySorbet or PastelTheme.SlateSky => PastelTheme.SkySorbet,
        _ => PastelTheme.Sakura
    };

    public static PastelTheme Resolved(this PastelTheme theme, bool isSystemDark, bool followSystem) =>
        followSystem ? (isSystemDark ? theme.DarkCounterpart() : theme.LightCounterpart()) : theme;

    public static string DisplayName(this PastelTheme theme) => theme switch
    {
        PastelTheme.Sakura => "Sakura Blush",
        PastelTheme.Matcha => "Matcha Mist",
        PastelTheme.Lavender => "Lavender Cloud",
        PastelTheme.Buttercream => "Buttercream",
        PastelTheme.SkySorbet => "Sky Sorbet",
        PastelTheme.MidnightSakura => "Midnight Sakura",
        PastelTheme.EspressoMatcha => "Espresso Matcha",
        PastelTheme.TwilightLavender => "Twilight Lavender",
        PastelTheme.SlateSky => "Slate Sky",
        _ => "Sakura Blush"
    };

    public static PastelPalette Palette(this PastelTheme theme) => theme switch
    {
        PastelTheme.Matcha => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0xF3FBF6, 0.97),
            HeaderBackground: PastelColor.FromHex(0xE7F7ED, 0.94),
            SidebarBackground: PastelColor.FromHex(0xECF9F1, 0.85),
            EditorBackground: PastelColor.FromHex(0xFFFFFF, 0.88),
            SelectedCard: PastelColor.FromHex(0xE0F6E9),
            IdleCard: PastelColor.FromHex(0xFFFFFF, 0.82),
            SecretRowBackground: PastelColor.FromHex(0xFFFFFF, 0.96),
            Border: PastelColor.FromHex(0xBBE3CA),
            PrimaryInk: PastelColor.FromHex(0x1E2923),
            SecondaryInk: PastelColor.FromHex(0x4E6156),
            Accent: PastelColor.FromHex(0x1E6D43),
            AccentSoft: PastelColor.FromHex(0xDCF4E6),
            Swatch: PastelColor.FromHex(0xC8EDD6)),

        PastelTheme.Lavender => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0xF7F5FF, 0.97),
            HeaderBackground: PastelColor.FromHex(0xEEE9FF, 0.94),
            SidebarBackground: PastelColor.FromHex(0xF1EEFF, 0.85),
            EditorBackground: PastelColor.FromHex(0xFFFFFF, 0.88),
            SelectedCard: PastelColor.FromHex(0xEAE4FF),
            IdleCard: PastelColor.FromHex(0xFFFFFF, 0.82),
            SecretRowBackground: PastelColor.FromHex(0xFFFFFF, 0.96),
            Border: PastelColor.FromHex(0xCFC3F7),
            PrimaryInk: PastelColor.FromHex(0x232033),
            SecondaryInk: PastelColor.FromHex(0x585270),
            Accent: PastelColor.FromHex(0x5B3FC4),
            AccentSoft: PastelColor.FromHex(0xE8E1FF),
            Swatch: PastelColor.FromHex(0xD9CFFF)),

        PastelTheme.Buttercream => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0xFFFBF2, 0.97),
            HeaderBackground: PastelColor.FromHex(0xFFF3DB, 0.94),
            SidebarBackground: PastelColor.FromHex(0xFFF6E5, 0.85),
            EditorBackground: PastelColor.FromHex(0xFFFFFF, 0.88),
            SelectedCard: PastelColor.FromHex(0xFEEFD0),
            IdleCard: PastelColor.FromHex(0xFFFFFF, 0.82),
            SecretRowBackground: PastelColor.FromHex(0xFFFFFF, 0.96),
            Border: PastelColor.FromHex(0xEFD29E),
            PrimaryInk: PastelColor.FromHex(0x2A2318),
            SecondaryInk: PastelColor.FromHex(0x625540),
            Accent: PastelColor.FromHex(0x8F490D),
            AccentSoft: PastelColor.FromHex(0xFDECC8),
            Swatch: PastelColor.FromHex(0xF9DFB0)),

        PastelTheme.SkySorbet => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0xF3F9FF, 0.97),
            HeaderBackground: PastelColor.FromHex(0xE5F2FF, 0.94),
            SidebarBackground: PastelColor.FromHex(0xEBF5FF, 0.85),
            EditorBackground: PastelColor.FromHex(0xFFFFFF, 0.88),
            SelectedCard: PastelColor.FromHex(0xE0F0FF),
            IdleCard: PastelColor.FromHex(0xFFFFFF, 0.82),
            SecretRowBackground: PastelColor.FromHex(0xFFFFFF, 0.96),
            Border: PastelColor.FromHex(0xB6D8FA),
            PrimaryInk: PastelColor.FromHex(0x1B2530),
            SecondaryInk: PastelColor.FromHex(0x4C5E72),
            Accent: PastelColor.FromHex(0x165E9F),
            AccentSoft: PastelColor.FromHex(0xDCEEFF),
            Swatch: PastelColor.FromHex(0xC4E2FF)),

        PastelTheme.MidnightSakura => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0x1D1621, 0.98),
            HeaderBackground: PastelColor.FromHex(0x261D2B, 0.96),
            SidebarBackground: PastelColor.FromHex(0x221A27, 0.92),
            EditorBackground: PastelColor.FromHex(0x1A141E, 0.96),
            SelectedCard: PastelColor.FromHex(0x3D2638),
            IdleCard: PastelColor.FromHex(0x2B2131, 0.92),
            SecretRowBackground: PastelColor.FromHex(0x261D2C, 0.98),
            Border: PastelColor.FromHex(0x54384E),
            PrimaryInk: PastelColor.FromHex(0xF7ECF0),
            SecondaryInk: PastelColor.FromHex(0xC6B1BC),
            Accent: PastelColor.FromHex(0xF48FB1),
            AccentSoft: PastelColor.FromHex(0x452437),
            Swatch: PastelColor.FromHex(0xC25982)),

        PastelTheme.EspressoMatcha => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0x151D19, 0.98),
            HeaderBackground: PastelColor.FromHex(0x1C2721, 0.96),
            SidebarBackground: PastelColor.FromHex(0x18221D, 0.92),
            EditorBackground: PastelColor.FromHex(0x131A17, 0.96),
            SelectedCard: PastelColor.FromHex(0x243B2E),
            IdleCard: PastelColor.FromHex(0x1F2B24, 0.92),
            SecretRowBackground: PastelColor.FromHex(0x1C2821, 0.98),
            Border: PastelColor.FromHex(0x334D3E),
            PrimaryInk: PastelColor.FromHex(0xEBF6EF),
            SecondaryInk: PastelColor.FromHex(0xA6C0B0),
            Accent: PastelColor.FromHex(0x7ED4A3),
            AccentSoft: PastelColor.FromHex(0x213E2E),
            Swatch: PastelColor.FromHex(0x4B996E)),

        PastelTheme.TwilightLavender => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0x181624, 0.98),
            HeaderBackground: PastelColor.FromHex(0x211E31, 0.96),
            SidebarBackground: PastelColor.FromHex(0x1D1A2B, 0.92),
            EditorBackground: PastelColor.FromHex(0x151320, 0.96),
            SelectedCard: PastelColor.FromHex(0x322B50),
            IdleCard: PastelColor.FromHex(0x252137, 0.92),
            SecretRowBackground: PastelColor.FromHex(0x211E32, 0.98),
            Border: PastelColor.FromHex(0x463E6B),
            PrimaryInk: PastelColor.FromHex(0xF0EDFA),
            SecondaryInk: PastelColor.FromHex(0xB6AFD1),
            Accent: PastelColor.FromHex(0xB9A3FA),
            AccentSoft: PastelColor.FromHex(0x332B52),
            Swatch: PastelColor.FromHex(0x7E69C9)),

        PastelTheme.SlateSky => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0x141B23, 0.98),
            HeaderBackground: PastelColor.FromHex(0x1B2530, 0.96),
            SidebarBackground: PastelColor.FromHex(0x18212B, 0.92),
            EditorBackground: PastelColor.FromHex(0x121820, 0.96),
            SelectedCard: PastelColor.FromHex(0x23384D),
            IdleCard: PastelColor.FromHex(0x1E2A36, 0.92),
            SecretRowBackground: PastelColor.FromHex(0x1B2632, 0.98),
            Border: PastelColor.FromHex(0x334A61),
            PrimaryInk: PastelColor.FromHex(0xEAF3FB),
            SecondaryInk: PastelColor.FromHex(0xA3B9D0),
            Accent: PastelColor.FromHex(0x7EC4F8),
            AccentSoft: PastelColor.FromHex(0x203950),
            Swatch: PastelColor.FromHex(0x4E8FC2)),

        _ => new PastelPalette(
            WindowBackground: PastelColor.FromHex(0xFFF6F9, 0.97),
            HeaderBackground: PastelColor.FromHex(0xFFECF2, 0.94),
            SidebarBackground: PastelColor.FromHex(0xFFF1F5, 0.85),
            EditorBackground: PastelColor.FromHex(0xFFFFFF, 0.88),
            SelectedCard: PastelColor.FromHex(0xFDE6EF),
            IdleCard: PastelColor.FromHex(0xFFFFFF, 0.82),
            SecretRowBackground: PastelColor.FromHex(0xFFFFFF, 0.96),
            Border: PastelColor.FromHex(0xF3C5D5),
            PrimaryInk: PastelColor.FromHex(0x24202E),
            SecondaryInk: PastelColor.FromHex(0x5B546A),
            Accent: PastelColor.FromHex(0xA1285B),
            AccentSoft: PastelColor.FromHex(0xFCE4EE),
            Swatch: PastelColor.FromHex(0xFAD1E0))
    };

    public static (PastelColor Dot, PastelColor BadgeBg) CategoryStyle(this NoteCategory cat) => cat switch
    {
        NoteCategory.Login => (PastelColor.FromHex(0xD6457A), PastelColor.FromHex(0xFCE2EC)),
        NoteCategory.ApiKey => (PastelColor.FromHex(0x6B4DE6), PastelColor.FromHex(0xEAE4FF)),
        NoteCategory.Secret => (PastelColor.FromHex(0x2B8A57), PastelColor.FromHex(0xDCF5E7)),
        NoteCategory.Server => (PastelColor.FromHex(0x2474BA), PastelColor.FromHex(0xDEEFFC)),
        NoteCategory.Finance => (PastelColor.FromHex(0xC46D1B), PastelColor.FromHex(0xFDF0D5)),
        _ => (PastelColor.FromHex(0x7A6F8E), PastelColor.FromHex(0xEFEBF7))
    };

    public static QuickLaunchColorStyle VisualStyle(this QuickLaunchColor color) => color switch
    {
        QuickLaunchColor.Rose => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xFDE2EA),
            HoverBackground: PastelColor.FromHex(0xFAD0DE),
            Border: PastelColor.FromHex(0xEE9EB8),
            Ink: PastelColor.FromHex(0x7A1C3E),
            Accent: PastelColor.FromHex(0xD6336C),
            Swatch: PastelColor.FromHex(0xF48FB1)),
        QuickLaunchColor.Peach => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xFEEBD9),
            HoverBackground: PastelColor.FromHex(0xFCDAC0),
            Border: PastelColor.FromHex(0xF1B484),
            Ink: PastelColor.FromHex(0x7D380E),
            Accent: PastelColor.FromHex(0xD96820),
            Swatch: PastelColor.FromHex(0xF8AD78)),
        QuickLaunchColor.Butter => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xFDF4CE),
            HoverBackground: PastelColor.FromHex(0xFBE9A8),
            Border: PastelColor.FromHex(0xE6C869),
            Ink: PastelColor.FromHex(0x6B4B0A),
            Accent: PastelColor.FromHex(0xC28D14),
            Swatch: PastelColor.FromHex(0xF3D46B)),
        QuickLaunchColor.Mint => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xDCF5E6),
            HoverBackground: PastelColor.FromHex(0xC5ECD5),
            Border: PastelColor.FromHex(0x8BD4AA),
            Ink: PastelColor.FromHex(0x165232),
            Accent: PastelColor.FromHex(0x268C55),
            Swatch: PastelColor.FromHex(0x7ED4A3)),
        QuickLaunchColor.Sky => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xDCEFFD),
            HoverBackground: PastelColor.FromHex(0xC3E3FC),
            Border: PastelColor.FromHex(0x89C2F3),
            Ink: PastelColor.FromHex(0x144978),
            Accent: PastelColor.FromHex(0x1F75C2),
            Swatch: PastelColor.FromHex(0x7EC1F8)),
        QuickLaunchColor.Lavender => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xEAE3FE),
            HoverBackground: PastelColor.FromHex(0xDCD1FD),
            Border: PastelColor.FromHex(0xB59FF5),
            Ink: PastelColor.FromHex(0x432487),
            Accent: PastelColor.FromHex(0x6E46C9),
            Swatch: PastelColor.FromHex(0xB39BF7)),
        QuickLaunchColor.Teal => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xD9F4F2),
            HoverBackground: PastelColor.FromHex(0xC0ECE9),
            Border: PastelColor.FromHex(0x7FD0CB),
            Ink: PastelColor.FromHex(0x104E4B),
            Accent: PastelColor.FromHex(0x1B8A84),
            Swatch: PastelColor.FromHex(0x72CEC8)),
        _ => new QuickLaunchColorStyle(
            Background: PastelColor.FromHex(0xECEEF3),
            HoverBackground: PastelColor.FromHex(0xDDE1EA),
            Border: PastelColor.FromHex(0xB8C0D0),
            Ink: PastelColor.FromHex(0x2E3748),
            Accent: PastelColor.FromHex(0x58657D),
            Swatch: PastelColor.FromHex(0xAEB8CB))
    };
}

public sealed record QuickLaunchColorStyle(
    PastelColor Background,
    PastelColor HoverBackground,
    PastelColor Border,
    PastelColor Ink,
    PastelColor Accent,
    PastelColor Swatch
);

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nook.Core.Models;

/// <summary>
/// Win32 RegisterHotKey modifier flags (MOD_ALT=0x1, MOD_CONTROL=0x2, MOD_SHIFT=0x4, MOD_WIN=0x8).
/// </summary>
[Flags]
public enum WinHotKeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

public sealed record WinHotKeyShortcut(uint VirtualKey, WinHotKeyModifiers Modifiers)
{
    public const uint VkSpace = 0x20;
    public const uint VkN = 0x4E;
    public const uint VkK = 0x4B;
    public const uint VkOem3 = 0xC0; // `~

    public static WinHotKeyShortcut DefaultSummon => new(VkSpace, WinHotKeyModifiers.Alt);

    public string DisplayString
    {
        get
        {
            var parts = new List<string>(5);
            if (Modifiers.HasFlag(WinHotKeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(WinHotKeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(WinHotKeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(WinHotKeyModifiers.Win)) parts.Add("Win");
            parts.Add(KeyDisplayName(VirtualKey));
            return string.Join(" + ", parts);
        }
    }

    public static string KeyDisplayName(uint vk) => vk switch
    {
        0x20 => "Space",
        0xC0 => "`",
        0x0D => "Enter",
        0x09 => "Tab",
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
        _ => $"VK_{vk:X2}"
    };
}

public enum AutoLockDuration
{
    Immediately = 0,
    OneMinute = 60,
    FiveMinutes = 300,
    FifteenMinutes = 900,
    Never = -1
}

public enum ClipboardClearDuration
{
    FifteenSeconds = 15,
    ThirtySeconds = 30,
    SixtySeconds = 60,
    Off = 0
}

public sealed class VaultProfile
{
    public static readonly Guid DefaultPrimaryId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Personal";
    public string? VaultPath { get; set; }
    public PastelTheme? Theme { get; set; }
    public string Icon { get; set; } = "🌸";

    public static VaultProfile CreateDefaultPrimary() => new()
    {
        Id = DefaultPrimaryId,
        Name = "Personal",
        VaultPath = null,
        Theme = null,
        Icon = "🌸"
    };
}

[JsonConverter(typeof(JsonStringEnumConverter<BackupVerificationState>))]
public enum BackupVerificationState
{
    [JsonStringEnumMemberName("notCreated")] NotCreated,
    [JsonStringEnumMemberName("createdNotTested")] CreatedNotTested,
    [JsonStringEnumMemberName("restoreTested")] RestoreTested,
    [JsonStringEnumMemberName("unknown")] Unknown
}

public static class BackupVerificationStateExtensions
{
    public static string DisplayLabel(this BackupVerificationState state) => state switch
    {
        BackupVerificationState.NotCreated => "Not created",
        BackupVerificationState.CreatedNotTested => "Created, not yet restore-tested",
        BackupVerificationState.RestoreTested => "Restore test completed",
        _ => "Status unknown"
    };
}

public sealed class AppSettings
{
    public const string AppVersion = "1.1.0";

    public PastelTheme Theme { get; set; } = PastelTheme.Sakura;
    public bool FollowSystemAppearance { get; set; }
    public WinHotKeyShortcut SummonShortcut { get; set; } = WinHotKeyShortcut.DefaultSummon;
    public AutoLockDuration AutoLock { get; set; } = AutoLockDuration.FiveMinutes;
    public ClipboardClearDuration ClipboardClear { get; set; } = ClipboardClearDuration.ThirtySeconds;
    public bool RequireBiometricUnlock { get; set; }
    public bool IsQuickLaunchCollapsed { get; set; }
    public bool HideOnOutsideClick { get; set; } = true;
    public bool HideFromScreenShare { get; set; } = true;
    public bool QuickPasteAutoDismiss { get; set; } = true;
    public List<VaultProfile> VaultProfiles { get; set; } = [VaultProfile.CreateDefaultPrimary()];
    public Guid? ActiveProfileId { get; set; } = VaultProfile.DefaultPrimaryId;

    [JsonPropertyName("backupVerification")]
    public BackupVerificationState BackupVerification { get; set; } = BackupVerificationState.NotCreated;

    public VaultProfile EnsureActiveProfile()
    {
        if (VaultProfiles is null || VaultProfiles.Count == 0)
        {
            VaultProfiles = [VaultProfile.CreateDefaultPrimary()];
        }
        var found = ActiveProfileId.HasValue
            ? VaultProfiles.FirstOrDefault(p => p.Id == ActiveProfileId.Value)
            : null;
        if (found is null)
        {
            found = VaultProfiles[0];
            ActiveProfileId = found.Id;
        }
        return found;
    }

    public PastelTheme EffectiveTheme(bool isSystemDark = false)
    {
        var baseTheme = EnsureActiveProfile().Theme ?? Theme;
        return baseTheme.Resolved(isSystemDark, FollowSystemAppearance);
    }
}

public sealed class SettingsStore
{
    private readonly string _settingsPath;

    public SettingsStore(string? settingsPath = null)
    {
        _settingsPath = settingsPath ?? DefaultSettingsPath();
    }

    public static string DefaultSettingsPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
        }
        return Path.Combine(localAppData, "Nook", "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return new AppSettings();
            var json = File.ReadAllText(_settingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_settingsPath, json);
    }
}

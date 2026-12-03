using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Nook.Core.Services;

using Forms = System.Windows.Forms;

namespace Nook.App.Interop;

/// <summary>
/// Auto-type is disabled: SendInput targets the global foreground window, and a focus
/// or session change can occur between any foreground check and input delivery.
/// </summary>
internal static class WindowsAutoTypeService
{
    public const string DisabledMessage =
        "Auto-Type is unavailable because input cannot be safely bound to the selected window.";

    // Fail closed for any future call site as well; no focus change or input is attempted.
    public static Task<bool> ExecuteStepsAsync(IntPtr targetHwnd, IReadOnlyList<AutoTypeStep> steps, int initialDelayMs = 150) =>
        Task.FromResult(false);
}

internal static class WindowsQrTotpImporter
{
    public static string? DecodeFromClipboard()
    {
        try
        {
            if (!Forms.Clipboard.ContainsImage()) return null;
            using var img = Forms.Clipboard.GetImage();
            if (img is null) return null;
            using var bmp = new Bitmap(img);
            return DecodeBitmap(bmp);
        }
        catch
        {
            return null;
        }
    }

    public static string? DecodeFromFile(string path)
    {
        try
        {
            using var bmp = new Bitmap(path);
            return DecodeBitmap(bmp);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Captures the primary display (while Nook is hidden/excluded from capture) and decodes any visible QR code.
    /// </summary>
    public static string? DecodeFromPrimaryScreen()
    {
        try
        {
            var bounds = Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
            using var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            }
            return DecodeBitmap(bmp);
        }
        catch
        {
            return null;
        }
    }

    public static string? DecodeBitmap(Bitmap source)
    {
        var w = source.Width;
        var h = source.Height;
        if (w < 21 || h < 21) return null;

        using var working = source.PixelFormat == PixelFormat.Format32bppArgb
            ? (Bitmap)source.Clone()
            : source.Clone(new Rectangle(0, 0, w, h), PixelFormat.Format32bppArgb);

        var rect = new Rectangle(0, 0, w, h);
        var data = working.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var raw = new byte[stride * h];
            Marshal.Copy(data.Scan0, raw, 0, raw.Length);

            var lum = new byte[w * h];
            for (var y = 0; y < h; y++)
            {
                var rowStart = y * stride;
                var dstRow = y * w;
                for (var x = 0; x < w; x++)
                {
                    var px = rowStart + x * 4;
                    var b = raw[px];
                    var g = raw[px + 1];
                    var r = raw[px + 2];
                    lum[dstRow + x] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
                }
            }

            return QrCodeCodec.DecodeFromGrayscale(lum, w, h);
        }
        finally
        {
            working.UnlockBits(data);
        }
    }
}

internal static class UsbDeviceMessageHelper
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DevBroadcastHdr
    {
        public uint Size;
        public uint DeviceType;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevBroadcastVolume
    {
        public uint Size;
        public uint DeviceType;
        public uint Reserved;
        public uint UnitMask;
        public ushort Flags;
    }

    public static uint? TryExtractVolumeUnitMask(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero) return null;
        try
        {
            var hdr = Marshal.PtrToStructure<DevBroadcastHdr>(lParam);
            if (hdr.DeviceType != 0x00000002u) return null; // DBT_DEVTYP_VOLUME
            var vol = Marshal.PtrToStructure<DevBroadcastVolume>(lParam);
            return vol.UnitMask;
        }
        catch
        {
            return null;
        }
    }
}

internal static class WindowsSystemThemeHelper
{
    public static bool IsSystemDarkMode()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int val)
            {
                return val == 0;
            }
        }
        catch { }
        return false;
    }
}

internal static class WindowsTerminalLauncher
{
    internal sealed record SshTarget(string Host, string? Username, int? Port);
    public const string FolderDisabledMessage =
        "Folder terminals are unavailable because vault-supplied environment variables can change shell startup behavior.";

    public static SshTarget? InferSshTarget(Nook.Core.Models.NoteItem note)
    {
        var hostEntry = note.Secrets.FirstOrDefault(s =>
        {
            if (string.IsNullOrWhiteSpace(s.Value)) return false;
            var l = s.Label.ToLowerInvariant();
            return l.Contains("ssh") || l.Contains("host") || l.Contains("server") || l == "ip" || l.Contains("address");
        });
        return ParseSshTarget(hostEntry?.Value, AutoTypeSequenceParser.FindUsernameSecret(note)?.Value);
    }

    internal static SshTarget? ParseSshTarget(string? raw, string? fallbackUsername = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var value = raw.Trim();
        if (value.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)) value = value[6..];
        else if (value.StartsWith("ssh ", StringComparison.OrdinalIgnoreCase)) value = value[4..];
        if (value.Length == 0 || value.Any(char.IsWhiteSpace) || value.Any(char.IsControl)) return null;

        string? username = null;
        var at = value.IndexOf('@');
        if (at >= 0)
        {
            if (at != value.LastIndexOf('@')) return null;
            username = value[..at];
            value = value[(at + 1)..];
        }
        else if (!string.IsNullOrWhiteSpace(fallbackUsername))
        {
            username = fallbackUsername.Trim();
        }

        string host;
        string? portText = null;
        if (value.StartsWith('['))
        {
            var close = value.IndexOf(']');
            if (close < 0) return null;
            host = value[1..close];
            var suffix = value[(close + 1)..];
            if (suffix.Length > 0)
            {
                if (!suffix.StartsWith(':')) return null;
                portText = suffix[1..];
            }
            if (!IsIpv6(host)) return null;
        }
        else if (value.Count(c => c == ':') > 1)
        {
            host = value;
            if (!IsIpv6(host)) return null;
        }
        else
        {
            var colon = value.IndexOf(':');
            host = colon < 0 ? value : value[..colon];
            if (colon >= 0) portText = value[(colon + 1)..];
        }

        int? port = null;
        if (portText is not null)
        {
            if (portText.Length == 0 || portText.Any(c => c is < '0' or > '9') ||
                !int.TryParse(portText, out var parsed) || parsed is < 1 or > 65535) return null;
            port = parsed;
        }
        var target = new SshTarget(host, username, port);
        return IsValidTarget(target) ? target : null;
    }

    private static bool IsIpv6(string value) =>
        !value.Contains('%') && System.Net.IPAddress.TryParse(value, out var ip) &&
        ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;

    private static bool IsValidTarget(SshTarget target)
    {
        if (target.Port is < 1 or > 65535) return false;
        if (target.Username is { } user &&
            (user.Length is < 1 or > 64 || !IsAsciiLetterOrDigit(user[0]) && user[0] != '_' ||
             user.Any(c => !IsAsciiLetterOrDigit(c) && c is not '_' and not '-' and not '.'))) return false;
        var host = target.Host;
        if (IsIpv6(host)) return true;
        if (host.Length is < 1 or > 253) return false;
        return host.TrimEnd('.').Split('.').All(label =>
            label.Length is >= 1 and <= 63 && IsAsciiLetterOrDigit(label[0]) &&
            IsAsciiLetterOrDigit(label[^1]) && label.All(c => IsAsciiLetterOrDigit(c) || c == '-'));
    }

    private static bool IsAsciiLetterOrDigit(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';

    internal static System.Diagnostics.ProcessStartInfo? BuildSshStartInfo(SshTarget target)
    {
        if (!IsValidTarget(target)) return null;
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = System.IO.Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"),
            UseShellExecute = false
        };
        if (target.Username is { } user) { psi.ArgumentList.Add("-l"); psi.ArgumentList.Add(user); }
        if (target.Port is { } port) { psi.ArgumentList.Add("-p"); psi.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        psi.ArgumentList.Add(target.Host);
        return psi;
    }

    public static bool LaunchSsh(SshTarget target) => Start(BuildSshStartInfo(target));

    private static bool Start(System.Diagnostics.ProcessStartInfo? psi)
    {
        if (psi is null) return false;
        try { using var process = System.Diagnostics.Process.Start(psi); return process is not null; }
        catch { return false; }
    }
}

internal static class WindowsPromptHelper
{
    public static string? PromptText(System.Windows.Window owner, string title, string label, string initialValue = "")
    {
        var dlg = new System.Windows.Window
        {
            Title = title,
            Width = 380,
            Height = 165,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            Owner = owner
        };
        var panel = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(14) };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = label,
            FontSize = 12,
            Margin = new System.Windows.Thickness(0, 0, 0, 6),
            TextWrapping = System.Windows.TextWrapping.Wrap
        });
        var tb = new System.Windows.Controls.TextBox
        {
            Text = initialValue,
            FontSize = 12.5,
            Padding = new System.Windows.Thickness(6, 4, 6, 4)
        };
        panel.Children.Add(tb);

        var btns = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new System.Windows.Thickness(0, 12, 0, 0)
        };
        string? result = null;
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", Width = 75, Margin = new System.Windows.Thickness(0, 0, 8, 0), IsCancel = true };
        cancel.Click += (_, _) => dlg.Close();
        var ok = new System.Windows.Controls.Button { Content = "OK", Width = 75, IsDefault = true };
        ok.Click += (_, _) => { result = tb.Text; dlg.DialogResult = true; dlg.Close(); };
        btns.Children.Add(cancel);
        btns.Children.Add(ok);
        panel.Children.Add(btns);

        dlg.Content = panel;
        dlg.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        return dlg.ShowDialog() == true ? result : null;
    }

    public static string? PromptPassword(System.Windows.Window owner, string title, string label, int minLength = 6)
    {
        var dlg = new System.Windows.Window
        {
            Title = title,
            Width = 400,
            SizeToContent = System.Windows.SizeToContent.Height,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            Owner = owner
        };
        var panel = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(14) };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = label,
            FontSize = 12,
            Margin = new System.Windows.Thickness(0, 0, 0, 8),
            TextWrapping = System.Windows.TextWrapping.Wrap
        });
        var pw = new System.Windows.Controls.PasswordBox
        {
            FontSize = 12.5,
            Padding = new System.Windows.Thickness(6, 5, 6, 5)
        };
        panel.Children.Add(pw);

        var errText = new System.Windows.Controls.TextBlock
        {
            Foreground = System.Windows.Media.Brushes.Crimson,
            FontSize = 11,
            Margin = new System.Windows.Thickness(0, 4, 0, 0),
            Visibility = System.Windows.Visibility.Collapsed
        };
        panel.Children.Add(errText);

        var btns = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new System.Windows.Thickness(0, 12, 0, 0)
        };
        string? result = null;
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", Width = 80, Margin = new System.Windows.Thickness(0, 0, 8, 0), IsCancel = true };
        cancel.Click += (_, _) => dlg.Close();
        var ok = new System.Windows.Controls.Button { Content = "Continue", Width = 90, IsDefault = true };
        ok.Click += (_, _) =>
        {
            if (pw.Password.Trim().Length < minLength)
            {
                errText.Text = $"Enter at least {minLength} characters.";
                errText.Visibility = System.Windows.Visibility.Visible;
                return;
            }
            result = pw.Password;
            dlg.DialogResult = true;
            dlg.Close();
        };
        btns.Children.Add(cancel);
        btns.Children.Add(ok);
        panel.Children.Add(btns);

        dlg.Content = panel;
        dlg.Loaded += (_, _) => pw.Focus();
        return dlg.ShowDialog() == true ? result : null;
    }

    public static void ShowJwtInspectorDialog(System.Windows.Window owner, JwtInspectionResult jwt, string label)
    {
        var dlg = new System.Windows.Window
        {
            Title = $"Offline JWT Inspector — {label}",
            Width = 460,
            Height = 360,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
            Owner = owner
        };
        var sp = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(14) };
        sp.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = $"Algorithm: {jwt.Algorithm}  |  {jwt.ExpirySummary()}",
            FontWeight = System.Windows.FontWeights.SemiBold,
            FontSize = 12.5,
            Margin = new System.Windows.Thickness(0, 0, 0, 4)
        });
        if (!string.IsNullOrEmpty(jwt.Issuer) || !string.IsNullOrEmpty(jwt.Subject))
        {
            sp.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"Issuer: {jwt.Issuer ?? "-"}   |   Subject: {jwt.Subject ?? "-"}",
                FontSize = 11.5,
                Margin = new System.Windows.Thickness(0, 0, 0, 8)
            });
        }
        sp.Children.Add(new System.Windows.Controls.TextBox
        {
            Text = jwt.PayloadJson,
            IsReadOnly = true,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Courier New"),
            FontSize = 11.5,
            Height = 230,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto
        });
        dlg.Content = sp;
        dlg.ShowDialog();
    }
}

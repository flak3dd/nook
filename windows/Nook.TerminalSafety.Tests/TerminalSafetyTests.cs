// Compiled by run_terminal_safety_tests.py with the actual interop classes and synthetic models.
// These tests never start a process, access a vault, or send input.
using System.Diagnostics;
using Nook.App.Interop;
using Nook.Core.Models;
using Nook.Core.Services;

internal static class TerminalSafetyTests
{
    private static int _assertions;

    private static void Check(bool condition, string message)
    {
        _assertions++;
        if (!condition) throw new Exception(message);
    }

    private static void EqualArgs(ProcessStartInfo? psi, params string[] expected)
    {
        Check(psi is not null, "Expected process description");
        Check(!psi!.UseShellExecute, "Process must not use shell execution");
        Check(psi.Arguments == "", "Process must not use a command string");
        Check(psi.ArgumentList.SequenceEqual(expected), "Argument boundaries differ");
    }

    public static async Task Main()
    {
        var ipv6 = WindowsTerminalLauncher.ParseSshTarget("ssh://alice@[2001:db8::1]:2222");
        Check(ipv6 is not null, "Valid SSH URI rejected");
        EqualArgs(WindowsTerminalLauncher.BuildSshStartInfo(ipv6!), "-l", "alice", "-p", "2222", "2001:db8::1");
        var named = WindowsTerminalLauncher.ParseSshTarget("ssh example.com", "my_user");
        Check(named is not null, "Valid SSH host rejected");
        EqualArgs(WindowsTerminalLauncher.BuildSshStartInfo(named!), "-l", "my_user", "example.com");
        var explicitUser = WindowsTerminalLauncher.ParseSshTarget("joe@host.example:22", "ignored@invalid");
        Check(explicitUser is not null, "Explicit username rejected");
        EqualArgs(WindowsTerminalLauncher.BuildSshStartInfo(explicitUser!), "-l", "joe", "-p", "22", "host.example");
        Check(WindowsTerminalLauncher.ParseSshTarget("2001:db8::1") is not null, "Bare IPv6 rejected");
        Check(WindowsTerminalLauncher.ParseSshTarget("127.0.0.1") is not null, "IPv4 rejected");

        foreach (var bad in new[] {
            "ssh host;calc", "host;calc", "host | calc", "host$(calc)", "host`calc`", "host\"calc",
            "host\ncalc", "-oProxyCommand=calc", "-host", "ssh -oProxyCommand=calc host",
            "ssh://user:pass@example.com", "user@@host", "user@", "@host", "host/path",
            "https://example.com", "host:0", "host:65536", "host:22x", "host:", "[::1]:-1",
            "[fe80::1%eth0]", "[notipv6]:22", "a..b", ".", "", "alice@-host", "-user@host"
        })
            Check(WindowsTerminalLauncher.ParseSshTarget(bad) is null, $"Accepted unsafe SSH target: {bad}");
        Check(WindowsTerminalLauncher.ParseSshTarget("host", "user;calc") is null, "Unsafe fallback username accepted");
        Check(WindowsTerminalLauncher.BuildSshStartInfo(new("-oProxyCommand=calc", null, null)) is null,
            "Caller bypassed host validation");
        Check(WindowsTerminalLauncher.BuildSshStartInfo(new("host", "bad name", null)) is null,
            "Caller bypassed username validation");
        Check(WindowsTerminalLauncher.BuildSshStartInfo(new("host", null, 65536)) is null,
            "Caller bypassed port validation");

        var note = new NoteItem { Secrets = [new SecretEntry { Label = "host", Value = "host;calc" }] };
        Check(WindowsTerminalLauncher.InferSshTarget(note) is null, "Inference accepted an unsafe vault value");

        Check(WindowsTerminalLauncher.FolderDisabledMessage.Contains("unavailable", StringComparison.Ordinal),
            "Disabled folder terminal status is unclear");

        var steps = new[] { new AutoTypeStep() };
        Check(!await WindowsAutoTypeService.ExecuteStepsAsync(IntPtr.Zero, steps), "Auto-type reported success without target");
        Check(!await WindowsAutoTypeService.ExecuteStepsAsync(new IntPtr(42), steps), "Auto-type reported success with target");
        Check(!await WindowsAutoTypeService.ExecuteStepsAsync(new IntPtr(42), Array.Empty<AutoTypeStep>()), "Empty auto-type reported success");
        Console.WriteLine($"Terminal safety tests passed ({_assertions} assertions; no processes, vaults, or keystrokes).");
    }
}

namespace Nook.Core.Models
{
    internal sealed class NoteItem { public List<SecretEntry> Secrets { get; set; } = []; }
    internal sealed class SecretEntry { public string Label { get; set; } = ""; public string Value { get; set; } = ""; }
}

namespace Nook.Core.Services
{
    internal sealed class AutoTypeStep;
    internal static class AutoTypeSequenceParser
    {
        public static Nook.Core.Models.SecretEntry? FindUsernameSecret(Nook.Core.Models.NoteItem note) =>
            note.Secrets.FirstOrDefault(s => s.Label.Equals("username", StringComparison.OrdinalIgnoreCase));
    }
}

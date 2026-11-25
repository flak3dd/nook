using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using Nook.Portable.Core;

namespace Nook.Portable.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var workspace = new PortableWorkspace();
        // Scope single-instance mutex to this specific portable directory so a USB stick never conflicts
        var mutexName = $@"Local\Com.Nook.Portable.Instance.{workspace.WorkspaceHash}";
        var summonName = $@"Local\Com.Nook.Portable.Summon.{workspace.WorkspaceHash}";

        using var mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
        var summonEvent = new EventWaitHandle(false, EventResetMode.AutoReset, summonName);

        if (!createdNew)
        {
            summonEvent.Set();
            return 0;
        }

        var app = new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };

        var startHidden = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        var readOnlyMode = args.Any(a =>
            string.Equals(a, "--readonly", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--read-only", StringComparison.OrdinalIgnoreCase));

        var win = new PortableMainWindow(workspace, summonEvent, startHidden, readOnlyMode);
        app.MainWindow = win;
        return app.Run();
    }
}

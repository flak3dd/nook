using System.Threading;
using System.Windows;

namespace Nook.App;

internal static class Program
{
    private const string MutexName = @"Local\Com.Nook.App.SingleInstance.v1";
    private const string SummonEventName = @"Local\Com.Nook.App.SummonEvent.v1";

    [STAThread]
    public static int Main(string[] args)
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        var summonEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SummonEventName);

        if (!createdNew)
        {
            // Another Nook background process is already running — signal it to pop to the front!
            summonEvent.Set();
            return 0;
        }

        var app = new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };

        var startHidden = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        var mainWindow = new MainWindow(summonEvent, startHidden);
        app.MainWindow = mainWindow;
        return app.Run();
    }
}

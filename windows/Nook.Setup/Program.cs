using System.Windows;

namespace Nook.Setup;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var isSilent = args.Any(a => string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase));
        var isUninstall = args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase));
        var isUninstallUi = args.Any(a => string.Equals(a, "--uninstall-ui", StringComparison.OrdinalIgnoreCase));

        if (isUninstall && isSilent)
        {
            InstallerEngine.RunUninstall(removeVaultData: false);
            return 0;
        }

        if (isSilent)
        {
            InstallerEngine.RunInstallAsync(new InstallOptions { LaunchAfterInstall = false }).GetAwaiter().GetResult();
            return 0;
        }

        var app = new Application();
        return app.Run(new SetupWindow(uninstallMode: isUninstall || isUninstallUi));
    }
}

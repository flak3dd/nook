namespace Nook.Portable.Installer;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Support headless portable extraction: Nook-Portable-Installer.exe --extract-to "E:\NookPortable"
        var idx = Array.FindIndex(args, a => string.Equals(a, "--extract-to", StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < args.Length)
        {
            PortableExtractorEngine.ExtractPortableBundleAsync(args[idx + 1], launchAfterExtract: false)
                .GetAwaiter().GetResult();
            return 0;
        }

        var app = new System.Windows.Application();
        return app.Run(new PortableInstallerWindow());
    }
}

using Avalonia;
using GameCartridge.Windows.Shell;

namespace GameCartridge.Launcher;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var instance = SingleInstance.Acquire();
        if (!instance.IsFirstInstance)
            return 0; // The running launcher was asked to come forward.

        App.StartupArgs = args;
        App.Instance = instance;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}

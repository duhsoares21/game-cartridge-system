using Avalonia;
using GameCartridge.Windows.Shell;

namespace GameCartridge.Launcher;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        App.StartupArgs = args;
        if (Infrastructure.PreviewMode.GetFolder(args) is not null)
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);

        using var instance = SingleInstance.Acquire(Core.Virtual.VirtualCartFile.FindArgument(args));
        if (!instance.IsFirstInstance)
            return 0; // The running launcher was asked to come forward (and to open the virtual cart).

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

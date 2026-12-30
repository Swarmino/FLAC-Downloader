using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;

namespace PlaylistFlac;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {

        if (args.Length == 2 && args[0] == "--restore-artwork")
        {
            FlacArtwork.RestoreMetadata(args[1], CancellationToken.None);
            Console.WriteLine("Original artwork metadata restored.");
            return 0;
        }
        Directory.CreateDirectory(AppState.StateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        EnvironmentGuard.EnsureWritableState(AppState.StateDirectory);
        EngineRunCleanup.RemoveAbandonedRunsIfIdle(DownloadEngine.DefaultStateRoot, null);
        try
        {
            return AppBuilder.Configure<MacApp>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            CrashLog.Record(ex);
            Console.Error.WriteLine("FLAC-Downloader stopped unexpectedly. See crash.log in the application state directory.");
            return 1;
        }
    }
}

internal sealed class MacApp : Application
{
    public override void Initialize()
    {
        Name = "FLAC-Downloader";
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

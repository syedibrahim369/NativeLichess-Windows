using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using NativeLichess.Lichess.Files;
using IFileActivatedEventArgs = Windows.ApplicationModel.Activation.IFileActivatedEventArgs;
using ILaunchActivatedEventArgs = Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs;

namespace NativeLichess;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => WriteCrashLog(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrashLog(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved(); // a forgotten task must not end the app
    }

    /// <summary>Keeps the details of a crash in %LOCALAPPDATA%\NativeLichess\crash.log (the last few).</summary>
    private static void WriteCrashLog(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NativeLichess");
            Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "crash.log");
            if (File.Exists(path) && new FileInfo(path).Length > 200_000) File.Delete(path);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] NativeLichess {typeof(App).Assembly.GetName().Version}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static MainWindow? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services.Notifier.Register();
        _ = Lichess.Openings.OpeningBook.WarmUpAsync(); // opening names, read once in the background
        var window = new MainWindow();
        MainWindow = window;
        _window = window;
        _window.Closed += (_, _) => Services.Notifier.Unregister();
        _window.Activate();
        Services.PlayService.Current.Initialize();
        _ = Services.AccountService.Current.RestoreAsync();

        // "NativeLichess.exe game.pgn": Explorer opening a file, or a file dropped on the app's icon.
        if (LaunchArguments.FilePath(Environment.GetCommandLineArgs().Skip(1)) is string path) window.OpenPgnFile(path);
        window.AfterFirstShown(Services.FileAssociations.OfferOnFirstLaunchAsync);
    }

    /// <summary>A second launch handed its activation to this, the running copy (see Program).</summary>
    internal static void OnRedirected(AppActivationArguments activation)
    {
        string? path = activation.Data switch
        {
            IFileActivatedEventArgs file => file.Files.Count > 0 ? file.Files[0].Path : null,
            ILaunchActivatedEventArgs launch => LaunchArguments.FilePath(launch.Arguments ?? ""),
            _ => null,
        };
        var window = MainWindow;
        window?.DispatcherQueue.TryEnqueue(() =>
        {
            window.BringToFront();
            if (path is not null) window.OpenPgnFile(path);
        });
    }
}

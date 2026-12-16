using Microsoft.UI.Xaml;

namespace NativeLichess;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    public static MainWindow? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services.Notifier.Register();
        var window = new MainWindow();
        MainWindow = window;
        _window = window;
        _window.Closed += (_, _) => Services.Notifier.Unregister();
        _window.Activate();
        Services.PlayService.Current.Initialize();
        _ = Services.AccountService.Current.RestoreAsync();
    }
}

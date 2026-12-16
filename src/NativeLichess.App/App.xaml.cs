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
        var window = new MainWindow();
        MainWindow = window;
        _window = window;
        _window.Activate();
        _ = Services.AccountService.Current.RestoreAsync();
    }
}

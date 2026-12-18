using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using NativeLichess.Pages;
using Windows.System;

namespace NativeLichess;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SizeToScreen(1280, 860);

        AddSectionShortcuts();
        Nav.SelectedItem = Nav.MenuItems[0];

        Services.AccountService.Current.PropertyChanged += (_, _) => UpdateAccountItem();
        UpdateAccountItem();

        var play = Services.PlayService.Current;
        play.Incoming.CollectionChanged += (_, _) => UpdatePlayBadge();
        play.GameStarted += OnGameStarted;
        Activated += (_, e) => Services.Notifier.WindowIsActive = e.WindowActivationState != WindowActivationState.Deactivated;
        Services.Notifier.Activated += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            Activate();
            if (Services.PlayService.Current.Incoming.Count > 0 && Services.PlayService.Current.ActiveGameId is null) ShowLobby();
        });
    }

    // ------------------------------------------------------------------ navigation from pages

    private Pages.AnalysisRequest? _pendingAnalysis;

    /// <summary>Shows a live game in the Play section.</summary>
    public void OpenGame(string gameId)
    {
        Services.PlayService.Current.ActiveGameId = gameId;
        if (ReferenceEquals(Nav.SelectedItem, PlayItem)) NavigateTo(typeof(GamePage), gameId);
        else Nav.SelectedItem = PlayItem;
    }

    /// <summary>Shows the Play lobby (a game in progress keeps going and can be resumed).</summary>
    public void ShowLobby()
    {
        Services.PlayService.Current.ActiveGameId = null;
        Services.OfflinePlay.Showing = false;
        if (ReferenceEquals(Nav.SelectedItem, PlayItem)) NavigateTo(typeof(PlayPage), null);
        else Nav.SelectedItem = PlayItem;
    }

    /// <summary>Shows the game against Stockfish on this PC (<see cref="Services.OfflinePlay.Current"/>).</summary>
    public void OpenOfflineGame()
    {
        Services.PlayService.Current.ActiveGameId = null;
        Services.OfflinePlay.Showing = true;
        if (ReferenceEquals(Nav.SelectedItem, PlayItem)) NavigateTo(typeof(OfflineGamePage), null);
        else Nav.SelectedItem = PlayItem;
    }

    public void ShowSettings() => Nav.SelectedItem = Nav.SettingsItem;

    /// <summary>Opens a game on the Analysis board.</summary>
    public void OpenAnalysis(Pages.AnalysisRequest request)
    {
        _pendingAnalysis = request;
        if (ReferenceEquals(Nav.SelectedItem, AnalysisItem)) NavigateTo(typeof(AnalysisPage), TakePendingAnalysis());
        else Nav.SelectedItem = AnalysisItem;
    }

    private Pages.AnalysisRequest? TakePendingAnalysis()
    {
        var request = _pendingAnalysis;
        _pendingAnalysis = null;
        return request;
    }

    /// <summary>A game started (accepted challenge, pairing, or Stockfish): open it unless another game is on screen.</summary>
    private void OnGameStarted(object? sender, string gameId)
    {
        bool watchingAnotherGame = ContentFrame.Content is GamePage && Services.PlayService.Current.ActiveGameId is string current && current != gameId;
        if (!watchingAnotherGame) OpenGame(gameId);
    }

    /// <summary>The number of incoming challenges, on the Play item.</summary>
    private void UpdatePlayBadge()
    {
        int count = Services.PlayService.Current.Incoming.Count;
        PlayItem.InfoBadge = count > 0 ? new InfoBadge { Value = count } : null;
    }

    private void NavigateTo(Type page, object? parameter)
    {
        ContentFrame.Navigate(page, parameter, new EntranceNavigationTransitionInfo());
        ContentFrame.BackStack.Clear();
    }

    /// <summary>The sidebar's bottom item shows who is signed in.</summary>
    private void UpdateAccountItem()
    {
        var account = Services.AccountService.Current.Account;
        AccountItem.Content = account?.DisplayName ?? "Sign in";
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>
    /// Opens at the given size in logical pixels (AppWindow.Resize takes physical pixels, so scale by DPI),
    /// capped to 92% of the screen's work area and centered.
    /// </summary>
    private void SizeToScreen(int logicalWidth, int logicalHeight)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        double scale = GetDpiForWindow(hwnd) / 96.0;
        var work = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        int width = (int)Math.Min(logicalWidth * scale, work.Width * 0.92);
        int height = (int)Math.Min(logicalHeight * scale, work.Height * 0.92);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
    }

    /// <summary>Ctrl+1..6 jump to each section; Ctrl+, opens Settings.</summary>
    private void AddSectionShortcuts()
    {
        for (int i = 0; i < Nav.MenuItems.Count; i++)
        {
            var item = (NavigationViewItem)Nav.MenuItems[i];
            var accelerator = new KeyboardAccelerator { Key = VirtualKey.Number1 + i, Modifiers = VirtualKeyModifiers.Control };
            accelerator.Invoked += (_, e) => { Nav.SelectedItem = item; e.Handled = true; };
            Nav.KeyboardAccelerators.Add(accelerator);
        }

        var settings = new KeyboardAccelerator { Key = (VirtualKey)188, Modifiers = VirtualKeyModifiers.Control }; // Ctrl+,
        settings.Invoked += (_, e) => { Nav.SelectedItem = Nav.SettingsItem; e.Handled = true; };
        Nav.KeyboardAccelerators.Add(settings);
        Nav.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string tag = args.IsSettingsSelected ? "Settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "Play";
        switch (tag)
        {
            case "Play":
                if (Services.PlayService.Current.ActiveGameId is string gameId) NavigateTo(typeof(GamePage), gameId);
                else if (Services.OfflinePlay.Showing && Services.OfflinePlay.Current is not null) NavigateTo(typeof(OfflineGamePage), null);
                else NavigateTo(typeof(PlayPage), null);
                break;
            case "Analysis":
                NavigateTo(typeof(AnalysisPage), TakePendingAnalysis());
                break;
            case "TV":
                NavigateTo(typeof(TvPage), null);
                break;
            case "Puzzles":
                NavigateTo(typeof(PuzzlesPage), null);
                break;
            case "TimedPuzzles":
                NavigateTo(typeof(TimedPuzzlesPage), null);
                break;
            case "Players":
                NavigateTo(typeof(PlayersPage), null);
                break;
            case "Settings" or "Account":
                NavigateTo(typeof(SettingsPage), null);
                break;
            default:
                NavigateTo(typeof(PlaceholderPage), tag);
                break;
        }
    }
}

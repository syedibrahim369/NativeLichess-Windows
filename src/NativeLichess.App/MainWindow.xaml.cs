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
        string icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (System.IO.File.Exists(icon)) AppWindow.SetIcon(icon);
        string logo = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png");
        if (System.IO.File.Exists(logo)) TitleIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(logo)) { DecodePixelWidth = 40 };
        SizeToScreen(1280, 860);

        AddSectionShortcuts();
        Nav.SelectedItem = PlayItem;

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

        // A dot on Settings when a newer version is out (checked at most once a day).
        Services.Updates.Changed += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (Nav.SettingsItem is NavigationViewItem settingsItem)
            {
                settingsItem.InfoBadge = Services.Updates.Available is null ? null : new InfoBadge();
                ToolTipService.SetToolTip(settingsItem, Services.Updates.Available is { } r ? $"Settings: version {r.Version} is available" : "Settings (Ctrl+,)");
            }
        });
        _ = Services.Updates.CheckDailyAsync();
    }

    // ------------------------------------------------------------------ navigation from pages

    private object? _pendingAnalysis; // an AnalysisRequest or a PgnFileRequest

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

    private Pages.WatchRequest? _pendingWatch;
    /// <summary>Watches one game live in the TV section.</summary>
    public void Watch(Pages.WatchRequest request)
    {
        var tv = Nav.MenuItems.OfType<NavigationViewItem>().First(i => (string)i.Tag == "TV");
        if (ReferenceEquals(Nav.SelectedItem, tv)) NavigateTo(typeof(TvPage), request);
        else
        {
            _pendingWatch = request;
            Nav.SelectedItem = tv;
        }
    }

    /// <summary>Opens a player's profile in Players.</summary>
    public void OpenProfile(string username)
    {
        var players = Nav.MenuItems.OfType<NavigationViewItem>().First(i => (string)i.Tag == "Players");
        if (ReferenceEquals(Nav.SelectedItem, players)) NavigateTo(typeof(PlayersPage), username);
        else
        {
            _pendingProfile = username;
            Nav.SelectedItem = players;
        }
    }

    private string? _pendingProfile;

    private string? _pendingTraining;

    /// <summary>Opens Training, on the Endgames tab if asked.</summary>
    public void OpenTraining(bool endgames)
    {
        string? section = endgames ? "endgames" : null;
        if (ReferenceEquals(Nav.SelectedItem, TrainingItem)) NavigateTo(typeof(TrainingPage), section);
        else
        {
            _pendingTraining = section;
            Nav.SelectedItem = TrainingItem;
        }
    }

    /// <summary>Opens a game on the Analysis board.</summary>
    public void OpenAnalysis(Pages.AnalysisRequest request)
    {
        _pendingAnalysis = request;
        if (ReferenceEquals(Nav.SelectedItem, AnalysisItem)) NavigateTo(typeof(AnalysisPage), TakePendingAnalysis());
        else Nav.SelectedItem = AnalysisItem;
    }

    private Pages.BoardEditorRequest? _pendingEditor;

    /// <summary>Opens the board editor (in the Analysis section).</summary>
    public void OpenBoardEditor(Pages.BoardEditorRequest request)
    {
        if (ReferenceEquals(Nav.SelectedItem, AnalysisItem))
        {
            NavigateTo(typeof(BoardEditorPage), request);
            return;
        }
        _pendingEditor = request;
        Nav.SelectedItem = AnalysisItem;
    }

    /// <summary>Back to the Analysis board as it was.</summary>
    public void ShowAnalysis()
    {
        if (ReferenceEquals(Nav.SelectedItem, AnalysisItem)) NavigateTo(typeof(AnalysisPage), null);
        else Nav.SelectedItem = AnalysisItem;
    }

    /// <summary>Opens a PGN file on the Analysis board (from Explorer, the command line or a second launch).</summary>
    public void OpenPgnFile(string path)
    {
        if (ContentFrame.Content is AnalysisPage page)
        {
            _ = page.OpenPgnFileAsync(path);
            return;
        }
        _pendingAnalysis = new Pages.PgnFileRequest(path);
        if (ReferenceEquals(Nav.SelectedItem, AnalysisItem)) NavigateTo(typeof(AnalysisPage), TakePendingAnalysis());
        else Nav.SelectedItem = AnalysisItem;
    }

    /// <summary>Brings the window forward (restoring it if minimized), for a file sent by a second launch.</summary>
    public void BringToFront()
    {
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
    }

    /// <summary>Runs <paramref name="action"/> once the window's content has loaded (dialogs need it).</summary>
    public void AfterFirstShown(Func<XamlRoot, Task> action)
    {
        if (Content is not FrameworkElement root) return;
        if (root.IsLoaded && root.XamlRoot is XamlRoot loaded)
        {
            _ = action(loaded);
            return;
        }
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            root.Loaded -= OnLoaded;
            if (root.XamlRoot is XamlRoot xamlRoot) _ = action(xamlRoot);
        }
        root.Loaded += OnLoaded;
    }

    private object? TakePendingAnalysis()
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

    /// <summary>The account button: Settings to sign in, or a menu for the player who is signed in.</summary>
    private void OnAccountClick(object sender, RoutedEventArgs e)
    {
        if (Services.AccountService.Current.Account is not { } me)
        {
            ShowSettings();
            return;
        }
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft };
        void Add(string text, string glyph, Action action)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("My profile", "\uE77B", () => OpenProfile(me.Username));
        Add("Open on lichess.org", "\uE8A7", () => _ = Launcher.LaunchUriAsync(new Uri($"https://lichess.org/@/{Uri.EscapeDataString(me.Username)}")));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Account settings", "\uE713", ShowSettings);
        menu.ShowAt(AccountButton);
    }

    /// <summary>The sidebar's account button shows who is signed in.</summary>
    private void UpdateAccountItem()
    {
        var account = Services.AccountService.Current.Account;
        AccountName.Text = account?.DisplayName ?? "Sign in";
        AccountInitial.Text = account?.Username[..1].ToUpperInvariant() ?? "";
        AccountIcon.Visibility = account is null ? Visibility.Visible : Visibility.Collapsed;
        var perf = account?.PerfFor("blitz") is { Games: > 0 } blitz ? ("Blitz", blitz)
            : account?.PerfFor("rapid") is { Games: > 0 } rapid ? ("Rapid", rapid)
            : ((string, Lichess.Models.Perf)?)null;
        AccountRating.Text = perf is var (name, p) && p.Rating is int rating ? $"{name} {rating}{(p.Prov == true ? "?" : "")}" : "";
        AccountRating.Visibility = AccountRating.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(AccountButton, account is null ? "Sign in" : $"Account: {account.Username}");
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

    /// <summary>Ctrl+1..9 jump to these sections; Ctrl+, opens Settings.</summary>
    private void AddSectionShortcuts()
    {
        string[] sections = ["Play", "Puzzles", "TimedPuzzles", "TV", "Analysis", "Players", "Training", "Friends", "Tournaments"];
        for (int i = 0; i < sections.Length; i++)
        {
            var item = Nav.MenuItems.OfType<NavigationViewItem>().First(n => (string)n.Tag == sections[i]);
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
                if (_pendingEditor is Pages.BoardEditorRequest editor)
                {
                    _pendingEditor = null;
                    NavigateTo(typeof(BoardEditorPage), editor);
                }
                else
                {
                    NavigateTo(typeof(AnalysisPage), TakePendingAnalysis());
                }
                break;
            case "TV":
                NavigateTo(typeof(TvPage), _pendingWatch);
                _pendingWatch = null;
                break;
            case "Puzzles":
                NavigateTo(typeof(PuzzlesPage), null);
                break;
            case "TimedPuzzles":
                NavigateTo(typeof(TimedPuzzlesPage), null);
                break;
            case "Players":
                NavigateTo(typeof(PlayersPage), _pendingProfile);
                _pendingProfile = null;
                break;
            case "Friends":
                NavigateTo(typeof(FriendsPage), null);
                break;
            case "Tournaments":
                NavigateTo(typeof(TournamentsPage), null);
                break;
            case "Broadcasts":
                NavigateTo(typeof(BroadcastsPage), null);
                break;
            case "Studies":
                NavigateTo(typeof(StudiesPage), null);
                break;
            case "Training":
                NavigateTo(typeof(TrainingPage), _pendingTraining);
                _pendingTraining = null;
                break;
            case "Settings":
                NavigateTo(typeof(SettingsPage), null);
                break;
            default:
                NavigateTo(typeof(PlaceholderPage), tag);
                break;
        }
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NativeLichess.Board;
using System.ComponentModel;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Lichess.Files;
using NativeLichess.Lichess.OAuth;
using NativeLichess.Services;

namespace NativeLichess.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly AppSettings _settings = AppSettings.Current;
    private Game _previewGame = new();

    public SettingsPage()
    {
        InitializeComponent();
        ShowAbout();

        foreach (var theme in BoardTheme.All)
        {
            var swatch = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var squares = new StackPanel { Orientation = Orientation.Horizontal };
            squares.Children.Add(new Rectangle { Width = 14, Height = 14, Fill = new SolidColorBrush(theme.Light) });
            squares.Children.Add(new Rectangle { Width = 14, Height = 14, Fill = new SolidColorBrush(theme.Dark) });
            swatch.Children.Add(squares);
            swatch.Children.Add(new TextBlock { Text = theme.Name });
            ThemeBox.Items.Add(new ComboBoxItem { Content = swatch, Tag = theme.Id });
            if (theme.Id == _settings.BoardTheme) ThemeBox.SelectedIndex = ThemeBox.Items.Count - 1;
        }

        foreach (var set in PieceSet.All)
        {
            var sample = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var pieces = new StackPanel { Orientation = Orientation.Horizontal };
            pieces.Children.Add(ChessBoard.CreatePieceVisual(new Piece(PieceType.Knight, Color.White), 24, set));
            pieces.Children.Add(ChessBoard.CreatePieceVisual(new Piece(PieceType.Queen, Color.Black), 24, set));
            sample.Children.Add(pieces);
            sample.Children.Add(new TextBlock { Text = set.Name, VerticalAlignment = VerticalAlignment.Center });
            PieceSetBox.Items.Add(new ComboBoxItem { Content = sample, Tag = set.Id });
            if (set.Id == PieceSet.Find(_settings.PieceSet).Id) PieceSetBox.SelectedIndex = PieceSetBox.Items.Count - 1;
        }

        Bind(CoordinatesSwitch, () => _settings.ShowCoordinates, v => _settings.ShowCoordinates = v);
        Bind(SoundsSwitch, () => _settings.Sounds, v => _settings.Sounds = v);
        Bind(LegalMovesSwitch, () => _settings.ShowLegalMoves, v => _settings.ShowLegalMoves = v);
        Bind(AnimationSwitch, () => _settings.AnimateMoves, v => _settings.AnimateMoves = v);
        Bind(AutoQueenSwitch, () => _settings.AutoQueen, v => _settings.AutoQueen = v);
        Bind(PremovesSwitch, () => _settings.Premoves, v => _settings.Premoves = v);
        Bind(ConfirmMovesSwitch, () => _settings.ConfirmMoves, v => _settings.ConfirmMoves = v);
        Bind(MaterialSwitch, () => _settings.ShowMaterial, v => _settings.ShowMaterial = v);
        Bind(NotificationsSwitch, () => _settings.Notifications, v => _settings.Notifications = v);
        InitEngineSettings();
        UpdatePgnStatus();

        Loaded += (_, _) =>
        {
            Account.PropertyChanged += OnAccountChanged;
            UpdateAccount();
        };
        Unloaded += (_, _) => Account.PropertyChanged -= OnAccountChanged;

        Preview.SetPosition(_previewGame.Current, animate: false);
        Preview.Movable = _previewGame.Current.SideToMove;
        Preview.MovePlayed += (_, move) =>
        {
            _previewGame.Play(move);
            Preview.SetPosition(_previewGame.Current, move);
            Preview.Movable = _previewGame.Current.SideToMove;
            if (_previewGame.Status != GameStatus.Ongoing) _previewGame = new Game();
        };
    }

    // ------------------------------------------------------------------ account

    private AccountService Account => AccountService.Current;

    private void OnAccountChanged(object? sender, PropertyChangedEventArgs e) => UpdateAccount();

    private void UpdateAccount()
    {
        var account = Account.Account;
        SignedOutPanel.Visibility = account is null ? Visibility.Visible : Visibility.Collapsed;
        SignedInPanel.Visibility = account is null ? Visibility.Collapsed : Visibility.Visible;

        SignInButton.IsEnabled = !Account.IsWorking;
        BusyRing.IsActive = Account.IsWorking;
        CancelSignInButton.Visibility = Account.IsWaitingForBrowser ? Visibility.Visible : Visibility.Collapsed;
        BrowserHint.Visibility = Account.IsWaitingForBrowser ? Visibility.Visible : Visibility.Collapsed;

        if (account is not null)
        {
            AvatarText.Text = account.Username[..1].ToUpperInvariant();
            AccountName.Text = account.DisplayName + (account.Patron == true ? "  ★" : "");
            string Rating(string key, string name) =>
                account.PerfFor(key) is { Rating: int r } p ? $"{name} {r}{(p.Prov == true ? "?" : "")}" : $"{name} –";
            AccountRatings.Text = string.Join("  ·  ",
                Rating("bullet", "Bullet"), Rating("blitz", "Blitz"), Rating("rapid", "Rapid"), Rating("classical", "Classical"));
        }

        var missing = Account.MissingScopes;
        ScopeWarning.IsOpen = account is not null && missing.Count > 0;
        ScopeWarning.Message =
            $"It can't use: {string.Join(", ", missing)}. Playing games, challenges and puzzles need these. " +
            "Sign out, then sign in with Lichess, or create a new token with the link under \"Use a personal API token instead\" (it ticks them all for you) and paste it.";

        AccountError.Message = Account.Error;
        AccountError.IsOpen = Account.Error is not null;

        var version = Account.Client.LastHttpVersion;
        ConnectionText.Text = version is null
            ? (LichessClient.IsHttp3Supported ? "HTTP/3 (QUIC) is available on this PC." : "HTTP/3 (QUIC) is not available on this PC; using HTTP/2.")
            : $"Connected to lichess.org over HTTP/{(version.Major >= 2 ? version.Major.ToString() : version.ToString())}.";
    }

    private void ShowAbout()
    {
        string version = System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "dev";
        int plus = version.IndexOf('+');
        VersionText.Text = $"Version {(plus > 0 ? version[..plus] : version)} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";

        ShowUpdateState();
        string icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png");
        if (File.Exists(icon)) AboutIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon));

        EngineText.Text = File.Exists(NativeLichess.Lichess.Engine.UciEngine.DefaultPath)
            ? "Live analysis, Game Review and offline play use Stockfish, bundled with the app. Stockfish is free software under the GNU GPL v3. It runs on this PC, and it is turned off while you play a live game against a person."
            : "Stockfish wasn't found in the app's Engine folder, so Game Review is unavailable. Run scripts\\get-stockfish.ps1 and rebuild.";
    }

    private void ShowUpdateState()
    {
        AutoUpdateToggle.IsOn = AppSettings.Current.CheckForUpdates;
        var release = Updates.Available;
        UpdateLink.Visibility = release is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateLink.Content = release is null ? "" : $"Download version {release.Version} from GitHub";
        if (release is not null && UpdateText.Text.Length == 0) UpdateText.Text = $"Version {release.Version} is available.";
    }

    private async void OnCheckForUpdates(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        UpdateBusy.IsActive = true;
        UpdateText.Text = "";
        UpdateText.Text = await Updates.CheckAsync();
        UpdateBusy.IsActive = false;
        UpdateButton.IsEnabled = true;
        ShowUpdateState();
    }

    private void OnAutoUpdateToggled(object sender, RoutedEventArgs e) => AppSettings.Current.CheckForUpdates = AutoUpdateToggle.IsOn;

    private async void OnOpenRelease(object sender, RoutedEventArgs e)
    {
        var url = Updates.Available?.HtmlUrl;
        var uri = url is not null && url.StartsWith("https://github.com/", StringComparison.Ordinal) ? new Uri(url) : NativeLichess.Lichess.Updates.UpdateChecker.ReleasesPage;
        await Windows.System.Launcher.LaunchUriAsync(uri);
    }

    private async void OnOpenLicence(object sender, RoutedEventArgs e)
    {
        string path = System.IO.Path.Combine(AppContext.BaseDirectory, "LICENSE.txt");
        if (File.Exists(path))
            await Windows.System.Launcher.LaunchFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(path));
        else
            await Windows.System.Launcher.LaunchUriAsync(new Uri("https://www.gnu.org/licenses/gpl-3.0.html"));
    }

    private async void OnSignIn(object sender, RoutedEventArgs e) => await Account.SignInWithBrowserAsync();

    private void OnCancelSignIn(object sender, RoutedEventArgs e) => Account.CancelSignIn();

    private async void OnUseToken(object sender, RoutedEventArgs e)
    {
        string token = TokenBox.Password;
        TokenBox.Password = "";
        await Account.UseTokenAsync(token);
    }

    private async void OnSignOut(object sender, RoutedEventArgs e) => await Account.SignOutAsync();

    private async void OnCreateToken(Microsoft.UI.Xaml.Documents.Hyperlink sender, Microsoft.UI.Xaml.Documents.HyperlinkClickEventArgs args) =>
        await Windows.System.Launcher.LaunchUriAsync(LichessOAuth.PersonalTokenUrl());

    private static void Bind(ToggleSwitch toggle, Func<bool> get, Action<bool> set)
    {
        toggle.IsOn = get();
        toggle.Toggled += (_, _) => set(toggle.IsOn);
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: string id }) _settings.BoardTheme = id;
    }

    private void OnPieceSetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PieceSetBox.SelectedItem is ComboBoxItem { Tag: string id }) _settings.PieceSet = id;
    }

    // ------------------------------------------------------------------ engine

    private bool _fillingEngine;

    private void InitEngineSettings()
    {
        _fillingEngine = true;
        int processors = Environment.ProcessorCount;
        var options = EngineSettings.Options(_settings.EngineLines, _settings.EngineDepth, _settings.EngineThreads, processors);
        EngineIntro.Text = File.Exists(UciEngine.DefaultPath)
            ? "The analysis board evaluates each position live with Stockfish on this PC."
            : "Stockfish isn't installed with this copy of the app, so the analysis board uses Lichess cloud evaluation and these settings don't apply.";

        for (int lines = EngineSettings.MinLines; lines <= EngineSettings.MaxLines; lines++)
            EngineLinesBox.Items.Add(new ComboBoxItem { Content = lines == 1 ? "1 line" : $"{lines} lines", Tag = lines });
        EngineLinesBox.SelectedIndex = options.Lines - EngineSettings.MinLines;

        foreach (int depth in EngineSettings.DepthChoices)
        {
            EngineDepthBox.Items.Add(new ComboBoxItem { Content = EngineSettings.DepthLabel(depth), Tag = depth });
            if (depth == (options.Depth ?? EngineSettings.Unlimited)) EngineDepthBox.SelectedIndex = EngineDepthBox.Items.Count - 1;
        }
        if (EngineDepthBox.SelectedIndex < 0) EngineDepthBox.SelectedIndex = EngineSettings.DepthChoices.ToList().IndexOf(EngineSettings.DefaultDepth);

        int defaultThreads = EngineSettings.DefaultThreads(processors);
        for (int threads = 1; threads <= processors; threads++)
            EngineThreadsBox.Items.Add(new ComboBoxItem { Content = threads == defaultThreads ? $"{threads} (default)" : $"{threads}", Tag = threads });
        EngineThreadsBox.SelectedIndex = options.Threads - 1;
        _fillingEngine = false;
    }

    private void OnEngineLinesChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingEngine && EngineLinesBox.SelectedItem is ComboBoxItem { Tag: int lines }) _settings.EngineLines = lines;
    }

    private void OnEngineDepthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingEngine && EngineDepthBox.SelectedItem is ComboBoxItem { Tag: int depth }) _settings.EngineDepth = depth;
    }

    private void OnEngineThreadsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingEngine || EngineThreadsBox.SelectedItem is not ComboBoxItem { Tag: int threads }) return;
        // The default is stored as 0, so it follows the computer if the settings move to another one.
        _settings.EngineThreads = threads == EngineSettings.DefaultThreads(Environment.ProcessorCount) ? 0 : threads;
    }

    // ------------------------------------------------------------------ files

    private void UpdatePgnStatus()
    {
        var state = FileAssociations.Pgn.State;
        PgnStatus.Text = FileAssociations.Describe();
        PgnRegisterButton.Visibility = state == PgnAssociationState.Ours ? Visibility.Collapsed : Visibility.Visible;
        PgnUnregisterButton.Visibility = state is PgnAssociationState.Ours or PgnAssociationState.UserChoiceElsewhere ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnRegisterPgn(object sender, RoutedEventArgs e)
    {
        try
        {
            await FileAssociations.AskAndRegisterAsync(XamlRoot);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            PgnStatus.Text = "Couldn't change it: " + ex.Message;
            return;
        }
        UpdatePgnStatus();
    }

    private void OnUnregisterPgn(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociations.Pgn.Unregister();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            PgnStatus.Text = "Couldn't change it: " + ex.Message;
            return;
        }
        UpdatePgnStatus();
    }}

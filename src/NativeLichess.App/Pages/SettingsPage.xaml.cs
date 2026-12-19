using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NativeLichess.Board;
using System.ComponentModel;
using NativeLichess.Chess;
using NativeLichess.Lichess;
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
        Bind(NotificationsSwitch, () => _settings.Notifications, v => _settings.Notifications = v);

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
        string icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Pieces", "cburnett", "wN.svg");
        if (File.Exists(icon)) AboutIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource(new Uri(icon));

        EngineText.Text = File.Exists(NativeLichess.Lichess.Engine.UciEngine.DefaultPath)
            ? "Game Review uses Stockfish, bundled with the app. Stockfish is free software under the GNU GPL v3. It runs on this PC, and it is turned off while you play a live game against a person."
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
}

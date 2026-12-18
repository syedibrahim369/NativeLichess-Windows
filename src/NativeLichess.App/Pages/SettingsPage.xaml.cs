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

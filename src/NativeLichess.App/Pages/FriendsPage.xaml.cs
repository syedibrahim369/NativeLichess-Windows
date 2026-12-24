using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;
using User = NativeLichess.Lichess.Models.User;

namespace NativeLichess.Pages;

/// <summary>The players you follow: who's online or playing, with watch, challenge and message.</summary>
public sealed partial class FriendsPage : Page
{
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private List<User> _following = [];
    private Dictionary<string, UserStatus> _status = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _load;

    public FriendsPage()
    {
        InitializeComponent();
        _statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
        AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key != VirtualKey.F5) return;
            _ = LoadAsync();
            e.Handled = true;
        }), handledEventsToo: true);
    }

    private static LichessClient Client => AccountService.Current.Client;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        AccountService.Current.PropertyChanged += OnAccountChanged;
        _ = LoadAsync();
        _statusTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        AccountService.Current.PropertyChanged -= OnAccountChanged;
        _statusTimer.Stop();
        _load?.Cancel();
    }

    /// <summary>At startup the page can open before the account has loaded.</summary>
    private void OnAccountChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        bool showingSignedOut = SignedOutPanel.Visibility == Visibility.Visible;
        if (showingSignedOut == (AccountService.Current.Account is not null)) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        _load?.Cancel();
        var cts = _load = new CancellationTokenSource();
        Message.IsOpen = false;
        bool signedIn = AccountService.Current.Account is not null;
        SignedOutPanel.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        if (!signedIn)
        {
            List.Children.Clear();
            EmptyText.Visibility = Visibility.Collapsed;
            SummaryText.Text = "";
            return;
        }
        Busy.IsActive = true;
        try
        {
            _following = await Client.FollowingAsync(cts.Token);
            await RefreshStatusAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException ex)
        {
            if (!cts.IsCancellationRequested) Show(Social.Explain(ex, "follow:read"), InfoBarSeverity.Error);
        }
        finally
        {
            if (_load == cts) Busy.IsActive = false;
        }
    }

    private async Task RefreshStatusAsync(CancellationToken ct = default)
    {
        if (_following.Count == 0)
        {
            Render();
            return;
        }
        try
        {
            var statuses = await Client.UserStatusAsync(_following.Select(u => u.Id), ct);
            _status = statuses.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        }
        catch (LichessException)
        {
            // Keep the last known status; the list itself still shows.
        }
        Render();
    }

    private UserStatus? StatusOf(User u) => _status.GetValueOrDefault(u.Id);

    /// <summary>Playing first, then online, then the rest, each alphabetically.</summary>
    private void Render()
    {
        List.Children.Clear();
        EmptyText.Visibility = _following.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int online = _following.Count(u => StatusOf(u)?.Online == true);
        int playing = _following.Count(u => StatusOf(u)?.Playing == true);
        SummaryText.Text = _following.Count == 0 ? "" :
            $"{_following.Count} followed · {online} online" + (playing > 0 ? $" · {playing} playing" : "");

        foreach (var u in _following
            .OrderByDescending(u => StatusOf(u)?.Playing == true)
            .ThenByDescending(u => StatusOf(u)?.Online == true)
            .ThenBy(u => u.Username, StringComparer.OrdinalIgnoreCase))
            List.Children.Add(Row(u, StatusOf(u)));
    }

    private Border Row(User u, UserStatus? s)
    {
        bool playing = s?.Playing == true, online = s?.Online == true;
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 10, 10, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 10,
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = new SolidColorBrush(online ? BoardTheme.Hex(0x629924) : BoardTheme.Hex(0x888888, 0.4)),
        };
        ToolTipService.SetToolTip(dot, playing ? "Playing" : online ? "Online" : "Offline");
        grid.Children.Add(dot);

        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = u.DisplayName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Children.Add(name);
        var details = new List<string>();
        if (playing) details.Add("Playing now");
        else if (s?.Streaming == true) details.Add("Streaming");
        foreach (string key in new[] { "blitz", "rapid", "classical", "bullet" })
            if (u.PerfFor(key) is { Rating: int r, Games: > 0 } p) details.Add($"{char.ToUpperInvariant(key[0])}{key[1..]} {r}{(p.Prov == true ? "?" : "")}");
        if (!online && u.SeenAt is long seen) details.Add("Seen " + Ago(DateTimeOffset.FromUnixTimeMilliseconds(seen)));
        text.Children.Add(new TextBlock { Text = string.Join(" · ", details.Take(4)), Opacity = 0.65, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (playing && s?.PlayingId is string gameId)
        {
            var watch = IconButton("\uE7B3", "Watch", "Watch their game live");
            watch.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            watch.Click += (_, _) => App.MainWindow?.Watch(new WatchRequest(gameId, ChessColor.White, $"Watching {u.Username}", u.Id));
            buttons.Children.Add(watch);
        }
        var challenge = IconButton("\uE768", null, "Challenge (opens their profile)");
        challenge.Click += (_, _) => App.MainWindow?.OpenProfile(u.Username);
        buttons.Children.Add(challenge);
        var message = IconButton("\uE8BD", null, "Send a message");
        message.Click += async (_, _) =>
        {
            if (await Social.ComposeMessageAsync(XamlRoot, u.Username) is (string notice, bool ok))
                Show(notice, ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        };
        buttons.Children.Add(message);
        var more = IconButton("\uE712", null, "More");
        var menu = new MenuFlyout();
        var profile = new MenuFlyoutItem { Text = "Profile", Icon = new FontIcon { Glyph = "\uE77B" } };
        profile.Click += (_, _) => App.MainWindow?.OpenProfile(u.Username);
        var site = new MenuFlyoutItem { Text = "Open on lichess.org", Icon = new FontIcon { Glyph = "\uE8A7" } };
        site.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/@/{Uri.EscapeDataString(u.Username)}"));
        var unfollow = new MenuFlyoutItem { Text = "Unfollow", Icon = new FontIcon { Glyph = "\uE8FB" } };
        unfollow.Click += async (_, _) => await UnfollowAsync(u);
        menu.Items.Add(profile);
        menu.Items.Add(site);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(unfollow);
        more.Flyout = menu;
        buttons.Children.Add(more);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);

        return new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
        };
    }

    private static Button IconButton(string glyph, string? label, string tip)
    {
        object content = new FontIcon { Glyph = glyph, FontSize = 14 };
        if (label is not null)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            panel.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
            panel.Children.Add(new TextBlock { Text = label });
            content = panel;
        }
        var button = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(button, tip);
        return button;
    }

    private async Task UnfollowAsync(User u)
    {
        string? error = await Social.SetFollowingAsync(u.Username, follow: false);
        if (error is not null)
        {
            Show(error, InfoBarSeverity.Error);
            return;
        }
        _following.Remove(u);
        Render();
        Show($"You no longer follow {u.Username}.", InfoBarSeverity.Informational);
    }

    private static string Ago(DateTimeOffset when)
    {
        var span = DateTimeOffset.Now - when;
        if (span.TotalMinutes < 60) return $"{Math.Max(1, (int)span.TotalMinutes)} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} h ago";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays} d ago";
        return when.ToLocalTime().ToString("d MMM yyyy");
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private void OnSignIn(object sender, RoutedEventArgs e) => App.MainWindow?.ShowSettings();

    private void Show(string text, InfoBarSeverity severity)
    {
        Message.Message = text;
        Message.Severity = severity;
        Message.IsOpen = true;
    }
}

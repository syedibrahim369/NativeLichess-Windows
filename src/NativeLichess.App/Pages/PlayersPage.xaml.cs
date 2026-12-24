using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Controls;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using Windows.System;
using User = NativeLichess.Lichess.Models.User;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// Players: search with suggestions, the leaderboards, and profiles with ratings, rating history,
/// results and recent games (which open on the Analysis board).
/// </summary>
public sealed partial class PlayersPage : Page
{
    private static readonly string[] Ranges = ["1M", "3M", "1Y", "All"];
    private static readonly SolidColorBrush Green = new(BoardTheme.Hex(0x629924));
    private static readonly SolidColorBrush Red = new(BoardTheme.Hex(0xCC3333));

    private Dictionary<string, List<LeaderboardUser>>? _boards;
    private User? _user;
    private List<RatingHistory> _history = [];
    private CancellationTokenSource? _load;
    private CancellationTokenSource? _suggest;
    private Dictionary<string, string> _suggestionNames = [];
    private string? _historyPerf;

    public PlayersPage()
    {
        InitializeComponent();
        RangePicker.Items = Ranges;
        RangePicker.SelectedIndex = 2;
        RangePicker.SelectionChanged += (_, _) => RenderChart();
        Loaded += (_, _) =>
        {
            MyProfileButton.Visibility = AccountService.Current.Account is null ? Visibility.Collapsed : Visibility.Visible;
            if (_boards is null && _user is null) _ = LoadLeaderboardsAsync();
        };
    }

    private static LichessClient Client => AccountService.Current.Client;

    /// <summary>Opens a profile from elsewhere in the app (the parameter is a username).</summary>
    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string username && username.Length > 0) _ = ShowAsync(username);
    }

    // ------------------------------------------------------------------ search

    private async void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        _suggest?.Cancel();
        string term = sender.Text.Trim();
        if (term.Length < 3)
        {
            sender.ItemsSource = null;
            return;
        }
        var cts = _suggest = new CancellationTokenSource();
        try
        {
            await Task.Delay(250, cts.Token);
            var users = await Client.AutocompleteAsync(term, cts.Token);
            _suggestionNames = [];
            var items = new List<string>();
            foreach (var u in users.Take(10))
            {
                string label = (u.Title is { Length: > 0 } t ? t + " " : "") + u.DisplayName + (u.Online == true ? "  ●" : "");
                _suggestionNames[label] = u.DisplayName;
                items.Add(label);
            }
            if (!cts.IsCancellationRequested) sender.ItemsSource = items;
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException)
        {
        }
    }

    private void OnSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string label && _suggestionNames.TryGetValue(label, out var name)) sender.Text = name;
    }

    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        string name = args.ChosenSuggestion is string label && _suggestionNames.TryGetValue(label, out var n) ? n : args.QueryText.Trim();
        if (name.Length > 0) _ = ShowAsync(name);
    }

    private void OnMyProfile(object sender, RoutedEventArgs e)
    {
        if (AccountService.Current.Account is User me) _ = ShowAsync(me.Username);
    }

    private void OnShowLeaderboards(object sender, RoutedEventArgs e)
    {
        _load?.Cancel();
        _user = null;
        SearchBox.Text = "";
        Message.IsOpen = false;
        ShowPanel(leaderboards: true);
        if (_boards is null) _ = LoadLeaderboardsAsync();
    }

    private void ShowPanel(bool leaderboards)
    {
        LeaderboardPanel.Visibility = leaderboards ? Visibility.Visible : Visibility.Collapsed;
        ProfilePanel.Visibility = leaderboards ? Visibility.Collapsed : Visibility.Visible;
        LeaderboardsButton.Visibility = leaderboards ? Visibility.Collapsed : Visibility.Visible;
        Scroller.ChangeView(null, 0, null, disableAnimation: true);
    }

    // ------------------------------------------------------------------ leaderboards

    private async Task LoadLeaderboardsAsync()
    {
        SetLoading(true);
        try
        {
            _boards = await Client.LeaderboardsAsync();
            RenderLeaderboards();
        }
        catch (LichessException ex)
        {
            ShowMessage("Couldn't load the leaderboards: " + ex.ShortMessage);
        }
        finally
        {
            SetLoading(false);
        }
    }

    private void RenderLeaderboards()
    {
        Boards.Children.Clear();
        if (_boards is null) return;
        LeaderboardsTitle.Visibility = Visibility.Visible;
        foreach (string perf in PerfInfo.Leaderboards)
        {
            if (!_boards.TryGetValue(perf, out var users)) continue;
            var list = new StackPanel { Spacing = 0 };
            list.Children.Add(new TextBlock { Text = PerfInfo.Name(perf), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(6, 0, 0, 6) });
            int rank = 1;
            foreach (var u in users.Take(10))
            {
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = rank++.ToString(CultureInfo.CurrentCulture), Opacity = 0.5, HorizontalAlignment = HorizontalAlignment.Right });
                row.Children.Add(Cell(new TextBlock { Text = u.Title ?? "", Foreground = TitleBrush, FontWeight = FontWeights.Bold }, 1));
                row.Children.Add(Cell(new TextBlock { Text = u.Username, TextTrimming = TextTrimming.CharacterEllipsis }, 2));
                row.Children.Add(Cell(new TextBlock { Text = u.Rating(perf).ToString(CultureInfo.CurrentCulture), FontWeight = FontWeights.SemiBold }, 3));
                string name = u.Username;
                list.Children.Add(FlatButton(row, () => _ = ShowAsync(name), $"Open {name}'s profile"));
            }
            Boards.Children.Add(new Border { Style = (Style)Application.Current.Resources["Card"], Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(8, 10, 8, 8), Child = list });
        }
    }

    // ------------------------------------------------------------------ profile

    private async Task ShowAsync(string username)
    {
        _load?.Cancel();
        var cts = _load = new CancellationTokenSource();
        Message.IsOpen = false;
        SearchBox.Text = username;
        SearchBox.ItemsSource = null;
        SetLoading(true);
        LeaderboardPanel.Visibility = Visibility.Collapsed;
        ProfilePanel.Visibility = Visibility.Collapsed;
        LeaderboardsButton.Visibility = Visibility.Visible;
        try
        {
            var userTask = Client.UserAsync(username, cts.Token);
            var historyTask = Client.RatingHistoryAsync(username, cts.Token);
            var user = await userTask;
            if (cts.IsCancellationRequested) return;
            _user = user;
            RenderProfile(user);
            ShowPanel(leaderboards: false);
            SetLoading(false);

            try { _history = await historyTask; }
            catch (LichessException) { _history = []; }
            if (cts.IsCancellationRequested) return;
            RenderHistory();

            GamesNote.Text = "Loading…";
            Games.Children.Clear();
            var games = await Client.UserGamesAsync(user.Username, 20, cts.Token);
            if (cts.IsCancellationRequested) return;
            RenderGames(user, games);
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException ex)
        {
            if (cts.IsCancellationRequested) return;
            SetLoading(false);
            if (_user?.Username.Equals(username, StringComparison.OrdinalIgnoreCase) == true)
            {
                GamesNote.Text = "Couldn't load the games: " + ex.ShortMessage;
                return;
            }
            ShowMessage(ex.StatusCode == 404 ? $"There is no Lichess player called “{username}”." : ex.ShortMessage);
            ShowPanel(leaderboards: true);
            if (_boards is null) _ = LoadLeaderboardsAsync();
        }
    }

    private void RenderProfile(User user)
    {
        Initial.Text = user.Username[..1].ToUpperInvariant();
        TitleBadge.Text = user.Title ?? "";
        TitleBadge.Visibility = string.IsNullOrEmpty(user.Title) ? Visibility.Collapsed : Visibility.Visible;
        NameText.Text = user.Username;
        OnlineBadge.Visibility = user.Online == true ? Visibility.Visible : Visibility.Collapsed;
        PatronIcon.Visibility = user.Patron == true ? Visibility.Visible : Visibility.Collapsed;
        SetText(RealName, user.Profile?.RealName);
        SetText(Bio, user.Profile?.Bio);

        var facts = new List<string>();
        if (user.Profile?.Location is { Length: > 0 } location) facts.Add(location);
        if (user.CreatedAt is long created) facts.Add("Joined " + FromMs(created).ToString("d MMM yyyy", CultureInfo.CurrentCulture));
        if (user.SeenAt is long seen) facts.Add("Active " + Ago(FromMs(seen)));
        if (user.Profile?.FideRating is int fide) facts.Add($"FIDE {fide}");
        if (user.PlayTime?.Total is long seconds) facts.Add($"{seconds / 3600:N0} hours played");
        SetText(Facts, string.Join("  ·  ", facts));
        TosWarning.Visibility = user.TosViolation == true ? Visibility.Visible : Visibility.Collapsed;
        DisabledNote.Visibility = user.Disabled == true ? Visibility.Visible : Visibility.Collapsed;

        var me = AccountService.Current.Account;
        ChallengeButton.Visibility = me is not null && me.Id != user.Id && user.Disabled != true ? Visibility.Visible : Visibility.Collapsed;
        bool other = me is not null && me.Id != user.Id && user.Disabled != true;
        FollowButton.Visibility = other && (user.Followable != false || user.Following == true) ? Visibility.Visible : Visibility.Collapsed;
        MessageButton.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
        ShowFollowing(user.Following == true);

        // Ratings, in Lichess's order, for every category played.
        Ratings.Children.Clear();
        foreach (string key in PerfInfo.Order)
        {
            if (user.PerfFor(key) is not Perf p) continue;
            bool score = PerfInfo.IsScore(key);
            if (score ? (p.Runs ?? 0) == 0 : (p.Games ?? 0) == 0) continue;
            Ratings.Children.Add(RatingCard(key, p, score));
        }

        // Results.
        Stats.Children.Clear();
        Stats.Children.Add(Donut);
        var c = user.Count;
        Donut.Set(c?.Win ?? 0, c?.Draw ?? 0, c?.Loss ?? 0);
        Stats.Children.Add(Stat("Games", c?.All, null));
        Stats.Children.Add(Stat("Rated", c?.Rated, null));
        Stats.Children.Add(Stat("Wins", c?.Win, Green));
        Stats.Children.Add(Stat("Draws", c?.Draw, null));
        Stats.Children.Add(Stat("Losses", c?.Loss, Red));
        if (c?.Playing is int playing && playing > 0) Stats.Children.Add(Stat("Playing now", playing, null));
        StatsCard.Visibility = c is null ? Visibility.Collapsed : Visibility.Visible;

        _history = [];
        HistoryCard.Visibility = Visibility.Collapsed;
        Games.Children.Clear();
        GamesNote.Text = "";
    }

    private Border RatingCard(string key, Perf p, bool score)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock { Text = PerfInfo.Name(key), Opacity = 0.65, FontWeight = FontWeights.SemiBold });
        var value = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        value.Children.Add(new TextBlock
        {
            Text = score ? (p.Score ?? 0).ToString(CultureInfo.CurrentCulture) : $"{p.Rating ?? 0}{(p.Prov == true ? "?" : "")}",
            FontSize = 26,
            FontWeight = FontWeights.Bold,
        });
        if (!score && p.Prog is int prog && prog != 0)
        {
            value.Children.Add(new TextBlock
            {
                Text = prog > 0 ? $"▲{prog}" : $"▼{-prog}",
                Foreground = prog > 0 ? Green : Red,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        panel.Children.Add(value);
        panel.Children.Add(new TextBlock
        {
            Text = score ? $"best score · {p.Runs:N0} runs" : p.Games == 1 ? "1 game" : $"{p.Games:N0} games",
            Opacity = 0.55,
            FontSize = 12,
        });
        var card = new Border { Style = (Style)Application.Current.Resources["Card"], Margin = new Thickness(0, 0, 10, 10), Child = panel };
        if (p.Prov == true) ToolTipService.SetToolTip(card, "Provisional rating: not enough rated games yet.");
        return card;
    }

    private static StackPanel Stat(string label, int? value, Brush? color)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var number = new TextBlock { Text = (value ?? 0).ToString("N0", CultureInfo.CurrentCulture), FontSize = 20, FontWeight = FontWeights.Bold };
        if (color is not null) number.Foreground = color;
        panel.Children.Add(number);
        panel.Children.Add(new TextBlock { Text = label, Opacity = 0.6, FontSize = 12 });
        return panel;
    }

    // ------------------------------------------------------------------ rating history

    private void RenderHistory()
    {
        var available = _history.Where(h => h.Entries.Count >= 2).OrderByDescending(h => h.Entries.Count).ToList();
        HistoryCard.Visibility = available.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryPerf.SelectionChanged -= OnHistoryPerfChanged;
        HistoryPerf.Items.Clear();
        foreach (var h in available) HistoryPerf.Items.Add(Capitalize(h.Name));
        HistoryPerf.SelectedItem = Capitalize(available.FirstOrDefault(h => SameName(h.Name, _historyPerf))?.Name ?? available.FirstOrDefault()?.Name ?? "");
        HistoryPerf.SelectionChanged += OnHistoryPerfChanged;
        RenderChart();
    }

    private void OnHistoryPerfChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryPerf.SelectedItem is string name) _historyPerf = name;
        RenderChart();
    }

    private void RenderChart()
    {
        if (_history.FirstOrDefault(h => SameName(h.Name, HistoryPerf.SelectedItem as string)) is not RatingHistory series)
        {
            Chart.Set([]);
            HistorySummary.Text = "";
            return;
        }
        var all = series.Entries;
        DateTime? start = RangePicker.SelectedIndex switch
        {
            0 => DateTime.Today.AddMonths(-1),
            1 => DateTime.Today.AddMonths(-3),
            2 => DateTime.Today.AddYears(-1),
            _ => null,
        };
        var points = all.ToList();
        if (start is DateTime s)
        {
            points = all.Where(p => p.Date >= s).ToList();
            // Start the line at the left edge with the rating the player had then.
            if (all.LastOrDefault(p => p.Date < s) is { Rating: > 0 } before) points.Insert(0, (s, before.Rating));
            if (points.Count > 0 && points[^1].Date < DateTime.Today) points.Add((DateTime.Today, points[^1].Rating));
        }
        Chart.Set(points);
        if (points.Count == 0)
        {
            HistorySummary.Text = "No rated games in this period.";
            return;
        }
        int diff = points[^1].Rating - points[0].Rating;
        HistorySummary.Text = $"{points[^1].Rating}  ({(diff >= 0 ? "+" : "")}{diff} in this period)  ·  peak {points.Max(p => p.Rating)}, lowest {points.Min(p => p.Rating)}";
    }

    // ------------------------------------------------------------------ games

    private void RenderGames(User user, List<GameExport> games)
    {
        Games.Children.Clear();
        GamesNote.Text = games.Count == 0 ? "No games yet." : "Click a game to open it on the Analysis board.";
        foreach (var g in games) Games.Children.Add(GameRow(user, g));
    }

    private UIElement GameRow(User user, GameExport g)
    {
        string result = g.ResultFor(user.Id);
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 6, 4, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 2 };
        var players = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        AddPlayer(players, g.Players.White);
        players.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "  vs  ", Foreground = new SolidColorBrush(BoardTheme.Hex(0x808080)) });
        AddPlayer(players, g.Players.Black);
        left.Children.Add(players);

        var details = new List<string>();
        if (g.Clock is { Initial: int initial, Increment: int increment }) details.Add($"{FormatInitial(initial)}+{increment}");
        details.Add(PerfInfo.Name(g.Perf ?? g.Speed ?? ""));
        details.Add(g.Rated == true ? "Rated" : "Casual");
        if (g.Opening?.Name is { Length: > 0 } opening) details.Add(opening);
        left.Children.Add(new TextBlock { Text = string.Join("  ·  ", details), Opacity = 0.6, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        grid.Children.Add(left);

        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(new TextBlock
        {
            Text = result switch { "win" => "Win", "loss" => "Loss", "playing" => "Playing", _ => "Draw" },
            Foreground = result switch { "win" => Green, "loss" => Red, _ => new SolidColorBrush(BoardTheme.Hex(0x9A9A9A)) },
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        if (g.CreatedAt is long created)
            right.Children.Add(new TextBlock { Text = Ago(FromMs(created)), Opacity = 0.6, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right });
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        var button = FlatButton(grid, () => OpenGame(user, g, review: false), "Open on the Analysis board");
        var flyout = new MenuFlyout();
        var analyse = new MenuFlyoutItem { Text = "Open on the Analysis board" };
        analyse.Click += (_, _) => OpenGame(user, g, review: false);
        var review = new MenuFlyoutItem { Text = "Game Review" };
        review.Click += (_, _) => OpenGame(user, g, review: true);
        var web = new MenuFlyoutItem { Text = "Open on lichess.org" };
        web.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/{g.Id}"));
        flyout.Items.Add(analyse);
        flyout.Items.Add(review);
        flyout.Items.Add(web);
        button.ContextFlyout = flyout;
        return button;
    }

    private static void AddPlayer(TextBlock block, GamePlayer p)
    {
        if (p.User?.Title is { Length: > 0 } title)
            block.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = title + " ", Foreground = TitleBrush, FontWeight = FontWeights.Bold });
        block.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = p.DisplayName, FontWeight = FontWeights.SemiBold });
        if (p.Rating is int rating)
            block.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = $" ({rating})", Foreground = new SolidColorBrush(BoardTheme.Hex(0x9A9A9A)) });
    }

    private void OpenGame(User user, GameExport g, bool review)
    {
        if (g.Variant is not (null or "standard" or "chess960" or "fromPosition"))
        {
            ShowMessage($"The Analysis board can't show {PerfInfo.Name(g.Variant)} games yet.", InfoBarSeverity.Informational);
            return;
        }
        Game game;
        try
        {
            var start = g.InitialFen is { Length: > 0 } fen ? Position.FromFen(fen, g.Variant == "chess960") : Position.Initial;
            game = new Game(start);
        }
        catch (FormatException)
        {
            ShowMessage("This game's starting position couldn't be read.");
            return;
        }
        foreach (string san in (g.Moves ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!game.TryPlaySan(san)) break;
        game.Headers["White"] = g.Players.White.DisplayName;
        game.Headers["Black"] = g.Players.Black.DisplayName;
        game.Headers["Site"] = $"https://lichess.org/{g.Id}";
        var orientation = g.IsBlack(user.Id) ? ChessColor.Black : ChessColor.White;
        App.MainWindow?.OpenAnalysis(new AnalysisRequest(game, orientation,
            $"{g.Players.White.DisplayName} vs {g.Players.Black.DisplayName}", AtEnd: !review, Review: review));
    }

    // ------------------------------------------------------------------ actions

    private async void OnChallenge(object sender, RoutedEventArgs e)
    {
        if (_user is not User user) return;
        var play = PlayService.Current;
        var clock = new ComboBox { Header = "Time control", MinWidth = 200 };
        foreach (string c in PlayService.ChallengeClocks) clock.Items.Add(c);
        clock.SelectedItem = play.ChallengeClock;
        var color = new SegmentedControl { Items = ["White", "Random", "Black"] };
        color.SelectedIndex = Math.Max(0, Array.IndexOf(PlayService.Colors, play.ChallengeColor));
        var rated = new ToggleSwitch { Header = "Rated", IsOn = play.ChallengeRated };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(clock);
        content.Children.Add(new TextBlock { Text = "Your colour" });
        content.Children.Add(color);
        content.Children.Add(rated);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Challenge {user.DisplayName}",
            Content = content,
            PrimaryButtonText = "Send challenge",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowOneAsync() != ContentDialogResult.Primary) return;
        if (clock.SelectedItem is string chosen) play.ChallengeClock = chosen;
        play.ChallengeColor = PlayService.Colors[Math.Clamp(color.SelectedIndex, 0, PlayService.Colors.Length - 1)];
        play.ChallengeRated = rated.IsOn;
        ChallengeButton.IsEnabled = false;
        await play.SendChallengeAsync(user.Username);
        ChallengeButton.IsEnabled = true;
        if (play.Notice is string notice)
            ShowMessage(notice + " The game opens when they accept.", notice.StartsWith("Challenge sent", StringComparison.Ordinal) ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private bool _following;

    private void ShowFollowing(bool following)
    {
        _following = following;
        FollowText.Text = following ? "Following" : "Follow";
        FollowIcon.Glyph = following ? "\uE8FB" : "\uE8FA";
        ToolTipService.SetToolTip(FollowButton, following ? "Click to unfollow" : "Follow to see them in Friends");
    }

    private async void OnFollow(object sender, RoutedEventArgs e)
    {
        if (_user is not User user) return;
        FollowButton.IsEnabled = false;
        bool follow = !_following;
        string? error = await Social.SetFollowingAsync(user.Username, follow);
        FollowButton.IsEnabled = true;
        if (error is null) ShowFollowing(follow);
        else ShowMessage(error);
    }

    private async void OnMessage(object sender, RoutedEventArgs e)
    {
        if (_user is not User user) return;
        if (await Social.ComposeMessageAsync(XamlRoot, user.Username) is (string text, bool ok))
            ShowMessage(text, ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    private async void OnOpenProfile(object sender, RoutedEventArgs e)
    {
        if (_user is User user) await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/@/{user.Username}"));
    }

    // ------------------------------------------------------------------ helpers

    private static Brush TitleBrush => new SolidColorBrush(BoardTheme.Hex(0xD59020));

    private static T Cell<T>(T element, int column) where T : FrameworkElement
    {
        Grid.SetColumn(element, column);
        return element;
    }

    private static Button FlatButton(UIElement content, Action click, string tooltip)
    {
        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(6, 3, 6, 3),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(button, tooltip);
        button.Click += (_, _) => click();
        return button;
    }

    private static void SetText(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string Capitalize(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    private static bool SameName(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static DateTime FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;

    private static string FormatInitial(int seconds) => seconds switch
    {
        15 => "¼",
        30 => "½",
        45 => "¾",
        _ => (seconds / 60).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>"just now", "5 minutes ago", "3 days ago" …</summary>
    public static string Ago(DateTime when)
    {
        var span = DateTime.Now - when;
        static string Plural(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")} ago";
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return Plural((int)span.TotalMinutes, "minute");
        if (span.TotalDays < 1) return Plural((int)span.TotalHours, "hour");
        if (span.TotalDays < 30) return Plural((int)span.TotalDays, "day");
        if (span.TotalDays < 365) return Plural((int)(span.TotalDays / 30), "month");
        return Plural((int)(span.TotalDays / 365), "year");
    }

    private void SetLoading(bool loading)
    {
        LoadingRing.IsActive = loading;
        LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowMessage(string text, InfoBarSeverity severity = InfoBarSeverity.Error)
    {
        Message.Message = text;
        Message.Severity = severity;
        Message.IsOpen = true;
    }
}

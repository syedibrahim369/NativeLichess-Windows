using NativeLichess.Controls;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;

namespace NativeLichess.Pages;

/// <summary>
/// The Play lobby: Stockfish on Lichess, quick pairing, challenging a friend or a bot, incoming and
/// outgoing challenges, and games in progress.
/// </summary>
public sealed partial class PlayPage : Page
{
    private const int ComputerTab = 0, PairingTab = 1, FriendTab = 2, BotsTab = 3;
    private static readonly string[] PerfKeys = ["bullet", "blitz", "rapid"];
    private static List<User> _bots = [];

    private CancellationTokenSource? _autocomplete;
    private Chess.Position _chess960Start = OfflineGame.RandomChess960Start();

    public PlayPage()
    {
        InitializeComponent();
        var play = PlayService.Current;

        Tabs.Items = ["Computer", "Pairing", "Friend", "Bots"];
        Tabs.SelectedIndex = play.LobbyTab;
        Tabs.SelectionChanged += (_, i) => { play.LobbyTab = i; ShowTab(); };

        VariantPicker.Items = ["Standard", "Chess960"];
        VariantPicker.SelectedIndex = play.Variant == "chess960" ? 1 : 0;
        VariantPicker.SelectionChanged += (_, i) =>
        {
            play.Variant = i == 1 ? "chess960" : "standard";
            if (i == 1) _chess960Start = OfflineGame.RandomChess960Start();
            UpdateBoard();
        };

        LevelPicker.Items = Enumerable.Range(1, 8).Select(i => i.ToString()).ToList();
        LevelPicker.SelectedIndex = play.AiLevel - 1;
        LevelPicker.SelectionChanged += (_, i) => play.AiLevel = i + 1;

        WherePicker.Items = ["On Lichess", "On this PC"];
        WherePicker.SelectedIndex = AppSettings.Current.PlayOffline ? 1 : 0;
        WherePicker.SelectionChanged += (_, i) => { AppSettings.Current.PlayOffline = i == 1; UpdateComputerPanel(); };

        int clockIndex = Math.Max(0, Array.IndexOf(PlayService.AiClocks, play.AiClock));
        foreach (string clock in PlayService.AiClocks) AiClockBox.Items.Add(clock);
        AiClockBox.SelectedIndex = clockIndex;

        AiColorPicker.Items = ["White", "Random", "Black"];
        AiColorPicker.SelectedIndex = Array.IndexOf(PlayService.Colors, play.AiColor);
        AiColorPicker.SelectionChanged += (_, i) => { play.AiColor = PlayService.Colors[i]; UpdateBoard(); };

        ChallengeColorPicker.Items = ["White", "Random", "Black"];
        ChallengeColorPicker.SelectedIndex = Array.IndexOf(PlayService.Colors, play.ChallengeColor);
        ChallengeColorPicker.SelectionChanged += (_, i) => { play.ChallengeColor = PlayService.Colors[i]; UpdateBoard(); };

        foreach (string clock in PlayService.ChallengeClocks) ChallengeClockBox.Items.Add(clock);
        ChallengeClockBox.SelectedItem = play.ChallengeClock;
        ChallengeRated.IsOn = play.ChallengeRated;
        SeekRated.IsOn = play.SeekRated;
        FriendBox.Text = play.FriendName;

        BuildPresets();
        ShowTab();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static LichessClient Client => AccountService.Current.Client;

    // ------------------------------------------------------------------ board

    /// <summary>Shows the start position of the chosen variant from the chosen side.</summary>
    private void UpdateBoard()
    {
        var play = PlayService.Current;
        string color = (SignedIn ? Tabs.SelectedIndex : ComputerTab) switch
        {
            ComputerTab => play.AiColor,
            PairingTab => "random",
            _ => play.ChallengeColor,
        };
        Board.Orientation = color == "black" ? Chess.Color.Black : Chess.Color.White;
        Board.SetPosition(play.Variant == "chess960" ? _chess960Start : Chess.Position.Initial, animate: false);
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double size = Math.Max(200, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight)));
        Board.Width = size;
        Board.Height = size;
    }

    /// <summary>In a small window the options take the whole page and the board steps aside.</summary>
    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool roomForBoard = e.NewSize.Width >= 680;
        BoardHost.Visibility = roomForBoard ? Visibility.Visible : Visibility.Collapsed;
        Root.ColumnSpacing = roomForBoard ? 28 : 0;
        BoardColumn.Width = roomForBoard ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        PanelColumn.Width = roomForBoard ? new GridLength(360) : new GridLength(1, GridUnitType.Star);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AccountService.Current.PropertyChanged += OnAccountChanged;
        PlayService.Current.PropertyChanged += OnPlayChanged;
        PlayService.Current.Incoming.CollectionChanged += OnChallengesChanged;
        PlayService.Current.Outgoing.CollectionChanged += OnChallengesChanged;
        UpdateSignedIn();
        UpdateSeek();
        UpdateNotice();
        RenderChallenges();
        _ = LoadOngoingAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        AccountService.Current.PropertyChanged -= OnAccountChanged;
        PlayService.Current.PropertyChanged -= OnPlayChanged;
        PlayService.Current.Incoming.CollectionChanged -= OnChallengesChanged;
        PlayService.Current.Outgoing.CollectionChanged -= OnChallengesChanged;
        _autocomplete?.Cancel();
    }

    private void OnAccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AccountService.LacksPlayScopes)) UpdateSignedIn();
        if (e.PropertyName != nameof(AccountService.Account)) return;
        UpdateSignedIn();
        _ = LoadOngoingAsync();
    }

    private void OnPlayChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayService.IsSeeking) or nameof(PlayService.SeekLabel): UpdateSeek(); break;
            case nameof(PlayService.Notice) or nameof(PlayService.LobbyError): UpdateNotice(); break;
        }
    }

    private void OnChallengesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RenderChallenges();

    private void UpdateSignedIn()
    {
        bool signedIn = AccountService.Current.IsSignedIn;
        SignedOutCard.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        // Signed out, only Stockfish on this PC is offered.
        Tabs.Visibility = OngoingCard.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        ScopeBar.IsOpen = signedIn && AccountService.Current.LacksPlayScopes;
        ShowTab();
        UpdateResumeBar();
    }

    private static bool SignedIn => AccountService.Current.IsSignedIn;

    private void ShowTab()
    {
        int tab = SignedIn ? Tabs.SelectedIndex : ComputerTab;
        ComputerPanel.Visibility = tab == ComputerTab ? Visibility.Visible : Visibility.Collapsed;
        UpdateComputerPanel();
        UpdateBoard();
        PairingPanel.Visibility = tab == PairingTab ? Visibility.Visible : Visibility.Collapsed;
        ChallengePanel.Visibility = tab is FriendTab or BotsTab ? Visibility.Visible : Visibility.Collapsed;

        bool bots = tab == BotsTab;
        FriendBox.Visibility = bots ? Visibility.Collapsed : Visibility.Visible;
        SendChallengeButton.Visibility = bots ? Visibility.Collapsed : Visibility.Visible;
        BotsPanel.Visibility = bots ? Visibility.Visible : Visibility.Collapsed;
        if (bots)
        {
            if (_bots.Count == 0) _ = LoadBotsAsync();
            else RenderBots();
        }
    }

    private void UpdateNotice()
    {
        var play = PlayService.Current;
        NoticeBar.Message = play.Notice;
        NoticeBar.IsOpen = play.Notice is not null;
        ErrorBar.Message = play.LobbyError;
        ErrorBar.IsOpen = play.LobbyError is not null;
    }

    private void OnNoticeClosed(InfoBar sender, InfoBarClosedEventArgs args) => PlayService.Current.Notice = null;

    private void OnErrorClosed(InfoBar sender, InfoBarClosedEventArgs args) => PlayService.Current.LobbyError = null;

    private void OnSignIn(object sender, RoutedEventArgs e) => App.MainWindow?.ShowSettings();

    // ------------------------------------------------------------------ computer

    private bool Offline => !SignedIn || AppSettings.Current.PlayOffline;

    private void UpdateComputerPanel()
    {
        bool offline = Offline;
        WhereRow.Visibility = SignedIn ? Visibility.Visible : Visibility.Collapsed;
        AiClockRow.Visibility = offline ? Visibility.Collapsed : Visibility.Visible;
        PlayAiText.Text = offline ? "Play offline" : "Play Stockfish";
        bool engine = OfflinePlay.EngineAvailable;
        OfflineNote.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
        OfflineNote.Text = engine
            ? "No clock and no account needed. Hints and takebacks are allowed, and an unfinished game is kept until you come back."
            : "Stockfish isn't installed in the app's Engine folder, so offline games aren't available.";
        PlayAiButton.IsEnabled = !offline || engine;
    }

    private void UpdateResumeBar()
    {
        var game = OfflinePlay.Current;
        ResumeCard.Visibility = game is { IsOver: false } && OfflinePlay.EngineAvailable ? Visibility.Visible : Visibility.Collapsed;
        if (game is null) return;
        int moves = (game.Game.PlyCount + 1) / 2;
        ResumeText.Text = $"{game.Title} · {moves} move{(moves == 1 ? "" : "s")}" +
            (game.IsPlayersTurn ? " · your turn" : "");
    }

    private void OnResumeOffline(object sender, RoutedEventArgs e) => App.MainWindow?.OpenOfflineGame();

    private async void OnAbandonOffline(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Abandon this game?",
            Content = "The unfinished game against Stockfish will be deleted.",
            PrimaryButtonText = "Abandon",
            CloseButtonText = "Keep it",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowOneAsync() != ContentDialogResult.Primary) return;
        OfflinePlay.Close();
        UpdateResumeBar();
    }

    private void StartOffline()
    {
        var play = PlayService.Current;
        var color = play.AiColor switch
        {
            "white" => Chess.Color.White,
            "black" => Chess.Color.Black,
            _ => Random.Shared.Next(2) == 0 ? Chess.Color.White : Chess.Color.Black,
        };
        var start = play.Variant == "chess960" ? _chess960Start : Chess.Position.Initial;
        OfflinePlay.Start(new OfflineGame(start, color, play.AiLevel));
        App.MainWindow?.OpenOfflineGame();
    }

    private void OnAiClockChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AiClockBox.SelectedItem is string clock) PlayService.Current.AiClock = clock;
    }

    private async void OnPlayAi(object sender, RoutedEventArgs e)
    {
        if (Offline)
        {
            if (OfflinePlay.Current is { IsOver: false })
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = "Start a new game?",
                    Content = "Your unfinished game against Stockfish will be deleted.",
                    PrimaryButtonText = "New game",
                    SecondaryButtonText = "Resume it",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Secondary,
                };
                var answer = await dialog.ShowOneAsync();
                if (answer == ContentDialogResult.Secondary) { App.MainWindow?.OpenOfflineGame(); return; }
                if (answer != ContentDialogResult.Primary) return;
            }
            StartOffline();
            return;
        }
        PlayAiButton.IsEnabled = false;
        AiBusy.IsActive = true;
        string? id = await PlayService.Current.StartAiGameAsync();
        PlayAiButton.IsEnabled = true;
        AiBusy.IsActive = false;
        if (id is not null) App.MainWindow?.OpenGame(id);
    }

    // ------------------------------------------------------------------ quick pairing

    /// <summary>One row of rapid time controls and one of classical.</summary>
    private void BuildPresets()
    {
        // Lichess counts a game as classical from 25 minutes (initial time + 40 × increment).
        foreach (var group in PlayService.SeekPresets.GroupBy(p => p.Minutes * 60 + p.Increment * 40 >= 1500))
        {
            var row = new Grid { ColumnSpacing = 8 };
            foreach (var (minutes, increment) in group)
            {
                var content = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center };
                content.Children.Add(new TextBlock { Text = $"{minutes}+{increment}", FontSize = 20, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
                content.Children.Add(new TextBlock { Text = group.Key ? "Classical" : "Rapid", Style = (Style)Application.Current.Resources["Hint"], HorizontalAlignment = HorizontalAlignment.Center });
                var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 70 };
                button.Click += (_, _) => PlayService.Current.Seek(minutes, increment);
                Grid.SetColumn(button, row.ColumnDefinitions.Count);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(button);
            }
            Presets.Children.Add(row);
        }
    }

    private void UpdateSeek()
    {
        var play = PlayService.Current;
        foreach (var button in Presets.Children.Cast<Grid>().SelectMany(row => row.Children).Cast<Control>()) button.IsEnabled = !play.IsSeeking;
        SeekingPanel.Visibility = play.IsSeeking ? Visibility.Visible : Visibility.Collapsed;
        SeekingText.Text = $"Waiting for an opponent ({play.SeekLabel})…";
    }

    private void OnSeekRatedToggled(object sender, RoutedEventArgs e) => PlayService.Current.SeekRated = SeekRated.IsOn;

    private void OnCancelSeek(object sender, RoutedEventArgs e) => PlayService.Current.CancelSeek();

    // ------------------------------------------------------------------ friend

    private async void OnFriendTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        PlayService.Current.FriendName = sender.Text;
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;

        _autocomplete?.Cancel();
        string term = sender.Text.Trim();
        if (term.Length < 3)
        {
            sender.ItemsSource = null;
            return;
        }
        var cts = new CancellationTokenSource();
        _autocomplete = cts;
        try
        {
            await Task.Delay(250, cts.Token);
            var users = await Client.AutocompleteAsync(term, cts.Token);
            if (cts.IsCancellationRequested) return;
            sender.ItemsSource = users.Take(8)
                .Select(u => (string.IsNullOrEmpty(u.Title) ? "" : u.Title + " ") + u.DisplayName + (u.Online == true ? "  ●" : ""))
                .ToList();
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException)
        {
        }
    }

    private void OnFriendSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        // "GM Name  ●" → "Name"
        string text = ((string)args.SelectedItem).Replace("●", "").Trim();
        sender.Text = text.Contains(' ') ? text[(text.LastIndexOf(' ') + 1)..] : text;
    }

    private async void OnFriendQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is not null) return;
        await SendChallengeAsync(sender.Text);
    }

    private async void OnSendChallenge(object sender, RoutedEventArgs e) => await SendChallengeAsync(FriendBox.Text);

    private async Task SendChallengeAsync(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return;
        SendChallengeButton.IsEnabled = false;
        await PlayService.Current.SendChallengeAsync(username);
        SendChallengeButton.IsEnabled = true;
    }

    private void OnChallengeClockChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChallengeClockBox.SelectedItem is string clock) PlayService.Current.ChallengeClock = clock;
    }

    private void OnChallengeRatedToggled(object sender, RoutedEventArgs e) => PlayService.Current.ChallengeRated = ChallengeRated.IsOn;

    // ------------------------------------------------------------------ bots

    private async Task LoadBotsAsync()
    {
        BotsBusy.IsActive = true;
        try
        {
            _bots = (await Client.OnlineBotsAsync(80)).OrderByDescending(Strength).ToList();
            RenderBots();
        }
        catch (LichessException ex)
        {
            PlayService.Current.LobbyError = ex.Message;
        }
        finally
        {
            BotsBusy.IsActive = false;
        }
    }

    /// <summary>A bot's best rating among the fast time controls it has actually played.</summary>
    private static int Strength(User bot) =>
        PerfKeys.Select(k => bot.PerfFor(k)).Where(p => p?.Games > 0).Select(p => p!.Rating ?? 0).DefaultIfEmpty(0).Max();

    private void RenderBots()
    {
        BotList.Children.Clear();
        string filter = BotFilter.Text.Trim();
        var bots = _bots.Where(b => filter.Length == 0 || b.Username.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (bots.Count == 0)
        {
            BotList.Children.Add(new TextBlock { Text = _bots.Count == 0 ? "No bots online right now." : "No bot matches that name.", Opacity = 0.6 });
            return;
        }
        foreach (var bot in bots)
        {
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 4, 4, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new FontIcon { Glyph = "", FontSize = 16, Foreground = new SolidColorBrush(BoardTheme.Hex(0x9B6DD7)) });

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = bot.Username, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            string ratings = string.Join("   ", PerfKeys
                .Where(k => bot.PerfFor(k)?.Games > 0)
                .Select(k => $"{char.ToUpperInvariant(k[0])}{k[1..]} {bot.PerfFor(k)!.Rating}"));
            if (ratings.Length > 0)
                text.Children.Add(new TextBlock { Text = ratings, Style = (Style)Application.Current.Resources["Hint"], TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            var challenge = new Button { Content = "Challenge" };
            string username = bot.Username;
            challenge.Click += async (_, _) =>
            {
                challenge.IsEnabled = false;
                await PlayService.Current.SendChallengeAsync(username);
                challenge.IsEnabled = true;
            };
            Grid.SetColumn(challenge, 2);
            row.Children.Add(challenge);
            BotList.Children.Add(row);
        }
    }

    private void OnBotFilterChanged(object sender, TextChangedEventArgs e) => RenderBots();

    private async void OnRefreshBots(object sender, RoutedEventArgs e) => await LoadBotsAsync();

    // ------------------------------------------------------------------ challenges

    private void RenderChallenges()
    {
        ChallengeList.Children.Clear();
        var play = PlayService.Current;
        foreach (var c in play.Incoming)
        {
            var accept = new Button { Content = "Accept", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            accept.Click += async (_, _) => { accept.IsEnabled = false; await play.AcceptAsync(c); };
            var decline = new Button { Content = "Decline" };
            decline.Click += async (_, _) => await play.DeclineAsync(c);
            string who = (c.Challenger?.Title is { } t ? t + " " : "") + (c.Challenger?.DisplayName ?? "Someone")
                + (c.Challenger?.Rating is int r ? $" ({r})" : "");
            ChallengeList.Children.Add(ChallengeRow("", BoardTheme.Hex(0xE69F00, 0.16), $"{who} challenges you", c.Summary, decline, accept));
        }
        foreach (var c in play.Outgoing)
        {
            var cancel = new Button { Content = "Cancel" };
            cancel.Click += async (_, _) => await play.CancelAsync(c);
            ChallengeList.Children.Add(ChallengeRow("", BoardTheme.Hex(0x808080, 0.12),
                $"Waiting for {c.DestUser?.DisplayName ?? "your opponent"} to accept", c.Summary, cancel));
        }
        ChallengeList.Visibility = ChallengeList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Border ChallengeRow(string glyph, Windows.UI.Color background, string title, string detail, params Button[] buttons)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new FontIcon { Glyph = glyph, FontSize = 22, VerticalAlignment = VerticalAlignment.Center });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = detail, Opacity = 0.7 });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var actions = new Grid { ColumnSpacing = 8 };
        foreach (var button in buttons)
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(button, actions.ColumnDefinitions.Count);
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.Children.Add(button);
        }
        var card = new StackPanel { Spacing = 10 };
        card.Children.Add(grid);
        card.Children.Add(actions);
        return new Border { Background = new SolidColorBrush(background), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12), Child = card };
    }

    // ------------------------------------------------------------------ ongoing games

    private async Task LoadOngoingAsync()
    {
        if (!AccountService.Current.IsSignedIn)
        {
            OngoingList.Children.Clear();
            return;
        }
        try
        {
            RenderOngoing(await Client.NowPlayingAsync());
        }
        catch (LichessException ex)
        {
            OngoingList.Children.Clear();
            OngoingList.Children.Add(new TextBlock { Text = ex.Message, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        }
    }

    private void RenderOngoing(List<NowPlaying> games)
    {
        OngoingList.Children.Clear();
        if (games.Count == 0)
        {
            OngoingList.Children.Add(new TextBlock { Text = "No games in progress.", Opacity = 0.6 });
            return;
        }
        foreach (var g in games.OrderByDescending(g => g.IsMyTurn == true))
        {
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(4, 4, 4, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = new SolidColorBrush(BoardTheme.Hex(0x808080)),
                Background = new SolidColorBrush(g.Color == "black" ? BoardTheme.Hex(0x262421) : BoardTheme.Hex(0xF2F2F2)),
            });

            string detail = string.Join(" · ", new[]
            {
                g.Opponent?.Rating?.ToString(),
                g.Speed is { Length: > 0 } s ? char.ToUpperInvariant(s[0]) + s[1..] : null,
                g.Rated == true ? "Rated" : "Casual",
            }.Where(x => x is not null));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = $"vs {g.OpponentName}", FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = detail, Style = (Style)Application.Current.Resources["Hint"], TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            if (g.IsMyTurn == true)
            {
                var badge = new Border
                {
                    Background = new SolidColorBrush(BoardTheme.Hex(0x629924, 0.3)),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 2, 10, 3),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "Your turn", FontWeight = FontWeights.Bold, FontSize = 12 },
                };
                Grid.SetColumn(badge, 2);
                row.Children.Add(badge);
            }

            var resume = new Button { Content = "Resume", VerticalAlignment = VerticalAlignment.Center };
            string id = g.GameId;
            resume.Click += (_, _) => App.MainWindow?.OpenGame(id);
            Grid.SetColumn(resume, 3);
            row.Children.Add(resume);
            OngoingList.Children.Add(row);
        }
    }

    private async void OnRefreshOngoing(object sender, RoutedEventArgs e) => await LoadOngoingAsync();
}

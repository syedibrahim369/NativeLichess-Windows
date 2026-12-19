using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>Arena tournaments: browse, see standings, join, pause or withdraw. Pairings arrive as games.</summary>
public sealed partial class TournamentsPage : Page
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(10) };
    private ArenaList? _list;
    private string? _selectedId;
    private Arena? _arena;
    private DateTimeOffset _arenaLoadedAt;
    private CancellationTokenSource? _detailLoad;

    public TournamentsPage()
    {
        InitializeComponent();
        ListPicker.Items = ["Playing now", "Starting soon", "Finished"];
        ListPicker.SelectedIndex = 0;
        ListPicker.SelectionChanged += (_, _) => RenderList();
        _refresh.Tick += async (_, _) =>
        {
            UpdateTimeText();
            if (_selectedId is string id && (DateTimeOffset.Now - _arenaLoadedAt).TotalSeconds >= 10) await LoadArenaAsync(id, quiet: true);
        };
        AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key != VirtualKey.F5) return;
            _ = LoadListAsync();
            e.Handled = true;
        }), handledEventsToo: true);
    }

    private static LichessClient Client => AccountService.Current.Client;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadListAsync();
        _refresh.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _refresh.Stop();
    }

    // ------------------------------------------------------------------ list

    private async Task LoadListAsync()
    {
        ListBusy.IsActive = true;
        try
        {
            _list = await Client.ArenasAsync();
            RenderList();
        }
        catch (LichessException ex)
        {
            ArenaList.Children.Clear();
            ArenaList.Children.Add(new TextBlock { Text = "Couldn't load tournaments: " + ex.ShortMessage, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        }
        finally
        {
            ListBusy.IsActive = false;
        }
    }

    private void RenderList()
    {
        ArenaList.Children.Clear();
        if (_list is null) return;
        var arenas = ListPicker.SelectedIndex switch
        {
            1 => (_list.Created ?? []).OrderBy(a => a.StartsAt).ToList(),
            2 => (_list.Finished ?? []).OrderByDescending(a => a.FinishesAt).ToList(),
            _ => (_list.Started ?? []).OrderByDescending(a => a.NbPlayers).ToList(),
        };
        if (arenas.Count == 0)
        {
            ArenaList.Children.Add(new TextBlock { Text = "Nothing here right now.", Opacity = 0.7 });
            return;
        }
        foreach (var a in arenas) ArenaList.Children.Add(ListRow(a));
    }

    private Button ListRow(ArenaSummary a)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = a.Clock?.Label ?? "",
            FontWeight = FontWeights.Bold,
            FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock { Text = a.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var facts = new List<string> { a.Perf?.Name ?? a.Variant?.Name ?? "", a.Rated == false ? "Casual" : "Rated" };
        if (a.Minutes is int m) facts.Add($"{m} min");
        if (a.Winner is { } w && ListPicker.SelectedIndex == 2) facts.Add("Won by " + w.DisplayName);
        text.Children.Add(new TextBlock { Text = string.Join(" · ", facts.Where(f => f.Length > 0)), Opacity = 0.65, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(new TextBlock { Text = When(a), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right });
        right.Children.Add(new TextBlock { Text = $"{a.NbPlayers ?? 0} players", FontSize = 12, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Right });
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 10, 6),
            Background = new SolidColorBrush(a.Id == _selectedId ? NativeLichess.Board.BoardTheme.Hex(0x3692E7, 0.18) : Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        button.Click += async (_, _) =>
        {
            _selectedId = a.Id;
            RenderList();
            await LoadArenaAsync(a.Id, quiet: false);
        };
        return button;
    }

    private static string When(ArenaSummary a)
    {
        var now = DateTimeOffset.Now;
        if (a.Status == 30 || a.Finishes < now) return a.Finishes is DateTimeOffset f ? "Ended " + f.ToLocalTime().ToString("HH:mm") : "Finished";
        if (a.Starts > now) return "Starts in " + Span(a.Starts.Value - now);
        return a.Finishes is DateTimeOffset end ? Span(end - now) + " left" : "Playing";
    }

    private static string Span(TimeSpan t) =>
        t.TotalMinutes < 1 ? "under a minute" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} min" : t.TotalDays < 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{(int)t.TotalDays} d";

    // ------------------------------------------------------------------ details

    private async Task LoadArenaAsync(string id, bool quiet)
    {
        _detailLoad?.Cancel();
        var cts = _detailLoad = new CancellationTokenSource();
        if (!quiet) DetailMessage.IsOpen = false;
        DetailBusy.IsActive = true;
        try
        {
            var arena = await Client.ArenaAsync(id, cts.Token);
            if (cts.IsCancellationRequested || id != _selectedId) return;
            _arena = arena;
            _arenaLoadedAt = DateTimeOffset.Now;
            RenderArena();
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException ex)
        {
            if (!quiet && !cts.IsCancellationRequested) ShowDetailMessage("Couldn't load the tournament: " + ex.ShortMessage, InfoBarSeverity.Error);
        }
        finally
        {
            if (_detailLoad == cts) DetailBusy.IsActive = false;
        }
    }

    private void RenderArena()
    {
        if (_arena is not Arena a) return;
        PickNote.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        ArenaName.Text = a.Name;
        var facts = new List<string>();
        if (a.Clock is { } c) facts.Add(c.Label);
        if (a.Perf?.Name is string perf) facts.Add(perf);
        facts.Add(a.Rated == false ? "Casual" : "Rated");
        if (a.Minutes is int m) facts.Add($"{m} minutes");
        if (a.Berserkable == true) facts.Add("Berserk allowed");
        facts.Add($"{a.NbPlayers ?? 0} players");
        ArenaFacts.Text = string.Join(" · ", facts);
        ArenaPositionText.Text = a.Position is { } p ? $"Starts from: {p.Eco} {p.Name}" : "";
        ArenaPositionText.Visibility = a.Position is null ? Visibility.Collapsed : Visibility.Visible;

        var failed = a.Verdicts?.List?.Where(v => v.Verdict is not null and not "ok").ToList() ?? [];
        ArenaConditions.Text = failed.Count > 0 ? "You can't join: " + string.Join("; ", failed.Select(v => $"{v.Condition} ({v.Verdict})")) : "";
        ArenaConditions.Visibility = failed.Count > 0 && AccountService.Current.Account is not null ? Visibility.Visible : Visibility.Collapsed;
        UpdateTimeText();
        UpdateJoinButtons(a, failed.Count > 0);

        if (a.Featured is { Id: string gameId } f && a.IsFinished != true)
        {
            FeaturedButton.Visibility = Visibility.Visible;
            FeaturedText.Text = $"Watch the top game: {Player(f.White)} vs {Player(f.Black)}";
            FeaturedButton.Tag = new WatchRequest(gameId, ChessColor.White, $"{f.White?.Name ?? "?"} vs {f.Black?.Name ?? "?"}");
        }
        else
        {
            FeaturedButton.Visibility = Visibility.Collapsed;
        }

        Standings.Children.Clear();
        var players = a.Standing?.Players ?? [];
        if (players.Count == 0) Standings.Children.Add(new TextBlock { Text = "No players yet.", Opacity = 0.6 });
        string? me = AccountService.Current.Account?.Username;
        foreach (var pl in players) Standings.Children.Add(StandingRow(pl, me));
    }

    private static string Player(ArenaFeaturedPlayer? p) =>
        p is null ? "?" : $"{(string.IsNullOrEmpty(p.Title) ? "" : p.Title + " ")}{p.Name} ({p.Rating})";

    private Grid StandingRow(ArenaPlayer p, string? me)
    {
        var row = new Grid { ColumnSpacing = 8, Height = 26 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        bool mine = me is not null && string.Equals(p.Name, me, StringComparison.OrdinalIgnoreCase);
        var weight = mine ? FontWeights.Bold : FontWeights.Normal;
        row.Children.Add(new TextBlock { Text = p.Rank?.ToString() ?? "", Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, FontWeight = weight });
        var name = new TextBlock
        {
            Text = $"{(string.IsNullOrEmpty(p.Title) ? "" : p.Title + " ")}{p.Name} {p.Rating}" + (p.Withdraw == true ? " (paused)" : ""),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = weight,
        };
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        var sheet = new TextBlock
        {
            Text = p.Sheet?.Scores is string s ? new string(s.Reverse().Take(14).ToArray()) : "",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(sheet, "Points per game, newest first (doubled while on a streak)");
        Grid.SetColumn(sheet, 2);
        row.Children.Add(sheet);
        var score = new TextBlock
        {
            Text = (p.Score ?? 0) + (p.Sheet?.Fire == true ? "🔥" : ""),
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(score, 3);
        row.Children.Add(score);
        return row;
    }

    private void UpdateTimeText()
    {
        if (_arena is not Arena a) return;
        double since = (DateTimeOffset.Now - _arenaLoadedAt).TotalSeconds;
        ArenaTime.Text =
            a.IsFinished == true ? "Finished" :
            a.SecondsToStart is int s && s - since > 0 ? "Starts in " + Clock(s - since) :
            a.SecondsToFinish is int f ? Clock(Math.Max(0, f - since)) + " left" :
            a.IsStarted == true ? "Playing" : "";
    }

    private static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Floor(seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    // ------------------------------------------------------------------ joining

    private static bool SupportedVariant(Arena a) => a.Variant is null or "standard" or "chess960";

    private void UpdateJoinButtons(Arena a, bool conditionsFail)
    {
        bool signedIn = AccountService.Current.Account is not null;
        bool finished = a.IsFinished == true;
        bool inIt = a.Me is not null;
        bool paused = a.Me?.Withdraw == true;
        bool playingOther = PlayService.Current.ActiveGameId is not null && a.Me?.GameId is null;

        JoinButton.Visibility = signedIn && !finished && (!inIt || paused) ? Visibility.Visible : Visibility.Collapsed;
        JoinText.Text = paused ? "Come back" : "Join";
        JoinButton.IsEnabled = !conditionsFail && SupportedVariant(a) && !playingOther;
        WithdrawButton.Visibility = signedIn && !finished && inIt && !paused ? Visibility.Visible : Visibility.Collapsed;
        WithdrawText.Text = a.IsStarted == true ? "Pause" : "Withdraw";
        ToolTipService.SetToolTip(WithdrawButton, a.IsStarted == true ? "Stop getting new games; your points stay. You can come back." : "Leave before it starts");

        string? note =
            !signedIn ? "Sign in to join tournaments." :
            finished ? null :
            !SupportedVariant(a) ? $"This app plays standard chess and Chess960, not {a.Variant}." :
            playingOther ? "Finish your current game first." :
            inIt && !paused && a.IsStarted == true ? "You're in. Your next game opens by itself when you're paired." :
            inIt && !paused ? "You're in. Games start when the tournament does: keep the app open." :
            null;
        JoinNote.Text = note ?? "";
        JoinNote.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnJoin(object sender, RoutedEventArgs e)
    {
        if (_arena is not Arena a) return;
        JoinButton.IsEnabled = false;
        try
        {
            await Client.JoinArenaAsync(a.Id);
            ShowDetailMessage("You've joined. Your games open by themselves when you're paired.", InfoBarSeverity.Success);
            await LoadArenaAsync(a.Id, quiet: true);
        }
        catch (LichessException ex)
        {
            ShowDetailMessage("Couldn't join: " + Social.Explain(ex, "tournament:write"), InfoBarSeverity.Error);
            JoinButton.IsEnabled = true;
        }
    }

    private async void OnWithdraw(object sender, RoutedEventArgs e)
    {
        if (_arena is not Arena a) return;
        WithdrawButton.IsEnabled = false;
        try
        {
            await Client.WithdrawArenaAsync(a.Id);
            ShowDetailMessage(a.IsStarted == true ? "Paused: you won't get new games until you come back." : "You've left the tournament.", InfoBarSeverity.Informational);
            await LoadArenaAsync(a.Id, quiet: true);
        }
        catch (LichessException ex)
        {
            ShowDetailMessage("Couldn't withdraw: " + Social.Explain(ex, "tournament:write"), InfoBarSeverity.Error);
        }
        finally
        {
            WithdrawButton.IsEnabled = true;
        }
    }

    private void OnWatchFeatured(object sender, RoutedEventArgs e)
    {
        if (FeaturedButton.Tag is WatchRequest request) App.MainWindow?.Watch(request);
    }

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e)
    {
        if (_arena is Arena a) await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/tournament/{a.Id}"));
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        _ = LoadListAsync();
        if (_selectedId is string id) _ = LoadArenaAsync(id, quiet: false);
    }

    private void ShowDetailMessage(string text, InfoBarSeverity severity)
    {
        DetailMessage.Message = text;
        DetailMessage.Severity = severity;
        DetailMessage.IsOpen = true;
    }
}

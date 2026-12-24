using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>Broadcasts of over-the-board events: live, upcoming and past, round by round.</summary>
public sealed partial class BroadcastsPage : Page
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(15) };
    private BroadcastTop? _top;
    private readonly List<BroadcastEntry> _past = [];
    private int? _nextPastPage;
    private BroadcastWithRounds? _event;
    private BroadcastRoundGames? _round;
    private string? _selectedTour;
    private bool _settingRounds;

    public BroadcastsPage()
    {
        InitializeComponent();
        ListPicker.Items = ["Live", "Upcoming", "Past"];
        ListPicker.SelectedIndex = 0;
        ListPicker.SelectionChanged += (_, _) => RenderList();
        _refresh.Tick += async (_, _) =>
        {
            if (_round?.Round is { Ongoing: true } r) await LoadRoundAsync(r.Id, quiet: true);
        };
        AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key != VirtualKey.F5) return;
            OnRefresh(this, new RoutedEventArgs());
            e.Handled = true;
        }), handledEventsToo: true);
    }

    private static LichessClient Client => AccountService.Current.Client;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_top is null) _ = LoadListAsync();
        _refresh.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _refresh.Stop();
    }

    // ------------------------------------------------------------------ events

    private async Task LoadListAsync()
    {
        ListBusy.IsActive = true;
        try
        {
            _top = await Client.BroadcastsAsync();
            _past.Clear();
            _past.AddRange(_top.Past?.CurrentPageResults ?? []);
            _nextPastPage = _top.Past?.NextPage;
            RenderList();
        }
        catch (LichessException ex)
        {
            EventList.Children.Clear();
            EventList.Children.Add(new TextBlock { Text = "Couldn't load broadcasts: " + ex.ShortMessage, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        }
        finally
        {
            ListBusy.IsActive = false;
        }
    }

    private void RenderList()
    {
        EventList.Children.Clear();
        if (_top is null) return;
        var entries = ListPicker.SelectedIndex switch
        {
            1 => _top.Upcoming ?? [],
            2 => _past,
            _ => (_top.Active ?? []).OrderByDescending(e => e.Round?.Ongoing == true).ThenByDescending(e => e.Tour.Tier).ToList(),
        };
        if (entries.Count == 0) EventList.Children.Add(new TextBlock { Text = "Nothing here right now.", Opacity = 0.7 });
        foreach (var e in entries) EventList.Children.Add(EventRow(e));
        if (ListPicker.SelectedIndex == 2 && _nextPastPage is int next)
        {
            var more = new Button { Content = "Show more", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            more.Click += async (_, _) => await LoadMorePastAsync(next);
            EventList.Children.Add(more);
        }
    }

    private async Task LoadMorePastAsync(int page)
    {
        ListBusy.IsActive = true;
        try
        {
            var top = await Client.BroadcastsAsync(page);
            _past.AddRange(top.Past?.CurrentPageResults ?? []);
            _nextPastPage = top.Past?.NextPage;
            RenderList();
        }
        catch (LichessException)
        {
        }
        finally
        {
            ListBusy.IsActive = false;
        }
    }

    private Button EventRow(BroadcastEntry e)
    {
        var text = new StackPanel { Spacing = 1 };
        var title = new Grid { ColumnSpacing = e.Round?.Ongoing == true ? 6 : 0 };
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (e.Round?.Ongoing == true)
            title.Children.Add(new Border
            {
                Background = new SolidColorBrush(NativeLichess.Board.BoardTheme.Hex(0xCC3333)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 0, 4, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "LIVE", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) },
            });
        var name = new TextBlock { Text = e.Tour.DisplayName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTipService.SetToolTip(name, e.Tour.DisplayName);
        Grid.SetColumn(name, 1);
        title.Children.Add(name);
        text.Children.Add(title);
        var facts = new List<string?> { e.Round?.DisplayName, e.Tour.DateRange, e.Tour.Info?.Location };
        if (ListPicker.SelectedIndex == 1 && e.Round?.Starts is DateTimeOffset s) facts[0] = $"{e.Round.DisplayName}, {s.ToLocalTime():ddd d MMM HH:mm}";
        text.Children.Add(new TextBlock { Text = string.Join(" · ", facts.Where(f => !string.IsNullOrEmpty(f))), Opacity = 0.65, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button
        {
            Content = text,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 8, 6),
            Background = new SolidColorBrush(e.Tour.Id == _selectedTour ? NativeLichess.Board.BoardTheme.Hex(0x3692E7, 0.18) : Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        button.Click += async (_, _) =>
        {
            _selectedTour = e.Tour.Id;
            RenderList();
            await LoadEventAsync(e.Tour.Id, e.Round?.Id);
        };
        return button;
    }

    private async Task LoadEventAsync(string tourId, string? roundId)
    {
        EventMessage.IsOpen = false;
        PickNote.Visibility = Visibility.Collapsed;
        EventPanel.Visibility = Visibility.Visible;
        EventBusy.IsActive = true;
        try
        {
            var ev = await Client.BroadcastAsync(tourId);
            if (tourId != _selectedTour) return;
            _event = ev;
            EventName.Text = ev.Tour.DisplayName;
            var info = ev.Tour.Info;
            EventFacts.Text = string.Join(" · ", new[] { info?.Format, info?.Tc, info?.Location, ev.Tour.DateRange }.Where(s => !string.IsNullOrEmpty(s)));

            var rounds = ev.Rounds ?? [];
            _settingRounds = true;
            RoundPicker.Items.Clear();
            foreach (var r in rounds) RoundPicker.Items.Add(new ComboBoxItem { Content = r.DisplayName + (r.Ongoing == true ? "  ● live" : ""), Tag = r.Id });
            int index = rounds.FindIndex(r => r.Id == roundId);
            if (index < 0) index = rounds.FindIndex(r => r.Ongoing == true);
            if (index < 0) index = rounds.FindLastIndex(r => r.Finished == true);
            if (index < 0) index = 0;
            RoundPicker.SelectedIndex = rounds.Count > 0 ? index : -1;
            _settingRounds = false;
            if (rounds.Count > 0) await LoadRoundAsync(rounds[index].Id, quiet: false);
            else
            {
                GameList.Children.Clear();
                RoundState.Text = "No rounds yet.";
            }
        }
        catch (LichessException ex)
        {
            ShowEventMessage("Couldn't load the event: " + ex.ShortMessage, InfoBarSeverity.Error);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowEventMessage("Couldn't show the event: " + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            EventBusy.IsActive = false;
        }
    }

    private async void OnRoundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingRounds || RoundPicker.SelectedItem is not ComboBoxItem { Tag: string id }) return;
        await LoadRoundAsync(id, quiet: false);
    }

    // ------------------------------------------------------------------ round

    private async Task LoadRoundAsync(string roundId, bool quiet)
    {
        if (!quiet) EventBusy.IsActive = true;
        try
        {
            var round = await Client.BroadcastRoundAsync(roundId);
            if (RoundPicker.SelectedItem is ComboBoxItem { Tag: string selected } && selected != roundId) return;
            _round = round;
            RenderRound();
        }
        catch (LichessException ex)
        {
            if (!quiet) ShowEventMessage("Couldn't load the round: " + ex.ShortMessage, InfoBarSeverity.Error);
        }
        finally
        {
            if (!quiet) EventBusy.IsActive = false;
        }
    }

    private void RenderRound()
    {
        if (_round is not BroadcastRoundGames round) return;
        var r = round.Round;
        RoundState.Text = r.Ongoing == true ? "Live: updates every 15 seconds"
            : r.Finished == true ? "Finished"
            : r.Starts is DateTimeOffset s ? $"Starts {s.ToLocalTime():ddd d MMM, HH:mm}"
            : "";
        GameList.Children.Clear();
        var games = round.Games ?? [];
        if (games.Count == 0)
        {
            GameList.Children.Add(new TextBlock { Text = "No games in this round yet.", Opacity = 0.7 });
            return;
        }
        foreach (var g in games) GameList.Children.Add(GameRow(r.Id, g));
    }

    private Button GameRow(string roundId, BroadcastGame g)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Position? position = null;
        if (g.Fen is string fen) Position.TryFromFen(fen, out position);
        var toMove = position?.SideToMove;
        grid.Children.Add(PlayerCell(g.White, g.Ongoing && toMove == ChessColor.White, HorizontalAlignment.Left));
        var result = new TextBlock
        {
            Text = g.Ongoing ? "vs" : (g.Status ?? "").Replace("1/2", "½"),
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = g.Ongoing ? 0.5 : 1,
        };
        Grid.SetColumn(result, 1);
        grid.Children.Add(result);
        var black = PlayerCell(g.Black, g.Ongoing && toMove == ChessColor.Black, HorizontalAlignment.Right);
        Grid.SetColumn(black, 2);
        grid.Children.Add(black);

        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 8, 6),
        };
        ToolTipService.SetToolTip(button, "Open on the Analysis board");
        button.Click += async (_, _) => await OpenGameAsync(roundId, g);
        return button;
    }

    private static StackPanel PlayerCell(BroadcastPlayer? p, bool toMove, HorizontalAlignment align)
    {
        var panel = new StackPanel { HorizontalAlignment = align };
        panel.Children.Add(new TextBlock
        {
            Text = (p?.DisplayName ?? "?") + (p?.Fed is string fed ? $" ({fed})" : ""),
            FontWeight = toMove ? FontWeights.Bold : FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = align,
        });
        var details = new List<string>();
        if (p?.Rating is int r) details.Add(r.ToString());
        if (p?.ClockSeconds is double c) details.Add(TimeSpan.FromSeconds(Math.Floor(c)).ToString(c >= 3600 ? @"h\:mm\:ss" : @"m\:ss"));
        panel.Children.Add(new TextBlock { Text = string.Join(" · ", details), FontSize = 12, Opacity = 0.65, HorizontalAlignment = align });
        return panel;
    }

    private async Task OpenGameAsync(string roundId, BroadcastGame g)
    {
        EventBusy.IsActive = true;
        try
        {
            string pgn = await Client.BroadcastGamePgnAsync(roundId, g.Id);
            var game = Pgn.Parse(pgn);
            string title = $"{g.White?.Name ?? "?"} vs {g.Black?.Name ?? "?"}";
            App.MainWindow?.OpenAnalysis(new AnalysisRequest(game, ChessColor.White, title, AtEnd: true));
        }
        catch (LichessException ex)
        {
            ShowEventMessage("Couldn't open the game: " + ex.ShortMessage, InfoBarSeverity.Error);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or InvalidOperationException)
        {
            ShowEventMessage("Couldn't read the game: " + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            EventBusy.IsActive = false;
        }
    }

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e)
    {
        string? url = _round?.Round.Url ?? _event?.Tour.Url;
        if (url is not null) await Launcher.LaunchUriAsync(new Uri(url));
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        _ = LoadListAsync();
        if (_round?.Round.Id is string id) _ = LoadRoundAsync(id, quiet: false);
    }

    private void ShowEventMessage(string text, InfoBarSeverity severity)
    {
        EventMessage.Message = text;
        EventMessage.Severity = severity;
        EventMessage.IsOpen = true;
    }
}

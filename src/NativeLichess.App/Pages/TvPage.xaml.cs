using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.Tv;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>A particular game to watch live (a friend's, or one from an arena).</summary>
/// <param name="Player">Whose side to show, when known only once the game's players come in.</param>
public sealed record WatchRequest(string GameId, ChessColor Orientation, string? Title, string? Player = null);

/// <summary>Lichess TV: the featured game of a channel, or any one game, streamed live with ticking clocks.</summary>
public sealed partial class TvPage : Page
{
    private WatchRequest? _watch;
    private static string _channel = "best"; // remembered while the app runs

    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private TvFeedState _state = new();
    private CancellationTokenSource? _feed;
    private bool _flipped;

    public TvPage()
    {
        InitializeComponent();
        Board.Movable = null; // watching only
        foreach (var channel in TvChannel.All)
        {
            Channels.Items.Add(new ListViewItem { Content = channel.Name, Tag = channel.Id });
            if (channel.Id == _channel) Channels.SelectedIndex = Channels.Items.Count - 1;
        }
        _clockTimer.Tick += (_, _) => UpdateClocks();
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
    }

    private static LichessClient Client => AccountService.Current.Client;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is WatchRequest watch) _watch = watch;
        Start();
        _clockTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _feed?.Cancel();
        _feed = null;
        _clockTimer.Stop();
    }

    private void OnChannelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Channels.SelectedItem is not ListViewItem { Tag: string id }) return;
        if (_watch is not null)
        {
            _watch = null;
            _channel = id;
            if (_feed is not null) Start();
            return;
        }
        if (id == _channel && _feed is not null) return;
        _channel = id;
        if (_feed is not null) Start(); // not yet on screen: OnNavigatedTo starts it
    }

    /// <summary>Starts (or restarts) streaming the selected channel.</summary>
    private void Start()
    {
        _feed?.Cancel();
        _feed = new CancellationTokenSource();
        _flipped = false;
        bool watching = _watch is not null;
        HeaderText.Text = _watch?.Title ?? "Lichess TV";
        IntroText.Text = watching ? "This game, streamed live." : "The best game being played right now on the selected channel, streamed live.";
        BackToTvButton.Visibility = watching ? Visibility.Visible : Visibility.Collapsed;
        Channels.Visibility = watching ? Visibility.Collapsed : Visibility.Visible;
        if (_watch is WatchRequest w)
        {
            Channels.SelectedIndex = -1;
            _state = new TvFeedState();
            _state.SetOrientation(w.Orientation);
            Render(animate: false);
            _ = RunWatchAsync(w.GameId, _feed.Token);
            return;
        }
        if (Channels.SelectedIndex < 0)
            Channels.SelectedIndex = TvChannel.All.ToList().FindIndex(c => c.Id == _channel);
        _state = new TvFeedState(chess960: _channel == "chess960");
        Render(animate: false);
        _ = RunFeedAsync(_channel, _feed.Token);
    }

    private void OnBackToTv(object sender, RoutedEventArgs e)
    {
        _watch = null;
        Start();
    }

    /// <summary>Streams one game until it ends; a dropped connection is picked up again.</summary>
    private async Task RunWatchAsync(string gameId, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 5 && !ct.IsCancellationRequested; attempt++)
        {
            ShowStatus("Connecting…", busy: true);
            try
            {
                await foreach (string line in Client.WatchGameAsync(gameId, ct))
                {
                    if (!_state.HandleGameStreamLine(line)) continue;
                    if (_watch?.Player is string p && _state.Black?.Id is string b && string.Equals(b, p, StringComparison.OrdinalIgnoreCase) && _state.Orientation != ChessColor.Black)
                        _state.SetOrientation(ChessColor.Black);
                    ShowStatus(_state.Finished is string f ? "The game is over (" + f + ")." : null);
                    Render(animate: _state.LastUpdateWasMove);
                }
                // Lichess ends the stream when the game ends.
                ShowStatus("The game is over.");
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (LichessException ex)
            {
                if (ct.IsCancellationRequested) return;
                ShowStatus(ex.StatusCode == 404 ? "This game couldn't be found." : ex.ShortMessage, busy: false);
                if (ex.StatusCode == 404) return;
            }
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task RunFeedAsync(string channel, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            ShowStatus("Connecting…", busy: true);
            try
            {
                await foreach (string line in Client.TvFeedAsync(channel, ct))
                {
                    if (!_state.HandleLine(line)) continue;
                    ShowStatus(null);
                    Render(animate: _state.LastUpdateWasMove);
                }
                // The feed ended (Lichess closes it now and then): reconnect.
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (LichessException ex)
            {
                if (ct.IsCancellationRequested) return;
                ShowStatus(ex.ShortMessage, busy: false);
                if (ex.StatusCode == 429)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(60), ct); }
                    catch (OperationCanceledException) { return; }
                }
            }
            try { await Task.Delay(TimeSpan.FromSeconds(2), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private ChessColor Orientation => _flipped ? _state.Orientation.Opposite() : _state.Orientation;

    private void Render(bool animate)
    {
        Board.Orientation = Orientation;
        Board.SetPosition(_state.Position, _state.LastMove, animate);
        TopBar.SetPlayer(_state.Player(Orientation.Opposite()), Orientation.Opposite());
        BottomBar.SetPlayer(_state.Player(Orientation), Orientation);
        TopBar.SetMaterial(_state.Position, Orientation.Opposite());
        BottomBar.SetMaterial(_state.Position, Orientation);
        OpenButton.IsEnabled = _state.GameId is not null;
        AnalyzeButton.IsEnabled = _state.GameId is not null;
        UpdateClocks();
    }

    private void UpdateClocks()
    {
        var top = Orientation.Opposite();
        var bottom = Orientation;
        TopBar.SetClock(_state.SecondsLeft(top), _state.ClockRunning(top));
        BottomBar.SetClock(_state.SecondsLeft(bottom), _state.ClockRunning(bottom));
    }

    private void ShowStatus(string? text, bool busy = false)
    {
        StatusPanel.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Text = text ?? "";
        StatusRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StatusRing.IsActive = busy;
    }

    private void Flip()
    {
        _flipped = !_flipped;
        Render(animate: false);
    }

    private void OnFlip(object sender, RoutedEventArgs e) => Flip();

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.F)
        {
            Flip();
            e.Handled = true;
        }
    }

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e)
    {
        if (_state.GameId is string id) await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/{id}"));
    }

    private void OnAnalyze(object sender, RoutedEventArgs e)
    {
        string? title = _state.White is { } w && _state.Black is { } b ? $"{w.DisplayName} vs {b.DisplayName}" : null;
        App.MainWindow?.OpenAnalysis(new AnalysisRequest(new Game(_state.Position), Orientation, title, AtEnd: true));
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double bars = 2 * 44 + 2 * 6;
        double size = Math.Max(160, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight - bars)));
        Board.Width = size;
        Board.Height = size;
        TopBar.Width = size;
        BottomBar.Width = size;
    }
}

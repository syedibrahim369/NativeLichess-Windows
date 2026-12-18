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

/// <summary>Lichess TV: the featured game of a channel, streamed live with ticking clocks.</summary>
public sealed partial class TvPage : Page
{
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
        if (Channels.SelectedItem is not ListViewItem { Tag: string id } || id == _channel && _feed is not null) return;
        _channel = id;
        if (_feed is not null) Start(); // not yet on screen: OnNavigatedTo starts it
    }

    /// <summary>Starts (or restarts) streaming the selected channel.</summary>
    private void Start()
    {
        _feed?.Cancel();
        _feed = new CancellationTokenSource();
        _state = new TvFeedState(chess960: _channel == "chess960");
        _flipped = false;
        Render(animate: false);
        _ = RunFeedAsync(_channel, _feed.Token);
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

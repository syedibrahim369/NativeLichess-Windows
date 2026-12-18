using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.Play;
using NativeLichess.Lichess.Puzzles;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// Timed Puzzles: solve as many as you can in 3 or 5 minutes (three mistakes end the run), or a
/// Streak with no clock where puzzles get harder and one mistake ends it. Practice only: nothing is
/// sent to Lichess. Personal bests are kept in the settings file.
/// </summary>
public sealed partial class TimedPuzzlesPage : Page
{
    private static readonly SolidColorBrush GreenBrush = new(BoardTheme.Hex(0x4C9A2A));
    private static readonly SolidColorBrush RedBrush = new(BoardTheme.Hex(0xC8463C));
    private static readonly SolidColorBrush ClearBrush = new(Microsoft.UI.Colors.Transparent);

    private readonly AppSettings _settings = AppSettings.Current;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private PuzzleRun? _run;
    private int _generation;
    private bool _busy;      // a reply or the next puzzle is on its way
    private bool _fetching;
    private bool _loading;
    private bool _newBest;

    public TimedPuzzlesPage()
    {
        InitializeComponent();
        ModePicker.Items = ["Timed", "Streak"];
        ModePicker.SelectedIndex = Math.Clamp(_settings.RaceMode, 0, 1);
        ModePicker.SelectionChanged += (_, i) => { _settings.RaceMode = i; ShowStart(); };
        DurationPicker.Items = PuzzleRun.Durations.Select(d => $"{d / 60} minutes").ToList();
        DurationPicker.SelectedIndex = Math.Max(0, PuzzleRun.Durations.ToList().IndexOf(_settings.RaceDuration));
        DurationPicker.SelectionChanged += (_, i) => _settings.RaceDuration = PuzzleRun.Durations[Math.Clamp(i, 0, PuzzleRun.Durations.Count - 1)];

        Board.MovePlayed += OnBoardMove;
        _timer.Tick += (_, _) => OnTick();
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
        ShowStart();
    }

    private static LichessClient Client => AccountService.Current.Client;

    private RunMode SelectedMode => ModePicker.SelectedIndex == 1 ? RunMode.Streak : RunMode.Timed;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_run?.Phase == RunPhase.Running) _timer.Start();
        else if (_run is null) ShowStart();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        // A timed run keeps its clock: leaving the page doesn't pause it (as on lichess.org).
        _timer.Stop();
    }

    // ------------------------------------------------------------------ screens

    private void ShowScreen(FrameworkElement screen)
    {
        StartScreen.Visibility = screen == StartScreen ? Visibility.Visible : Visibility.Collapsed;
        RunScreen.Visibility = screen == RunScreen ? Visibility.Visible : Visibility.Collapsed;
        DoneScreen.Visibility = screen == DoneScreen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowStart()
    {
        ShowScreen(StartScreen);
        bool streak = SelectedMode == RunMode.Streak;
        ModeIcon.Glyph = streak ? "\uE945" : "\uE916";
        ModeTitle.Text = streak ? "Puzzle Streak" : "Timed Puzzles";
        ModeText.Text = streak
            ? "No clock. Puzzles start easy and get harder. One wrong move ends your streak, but you can skip one puzzle per run."
            : "Solve as many puzzles as you can before time runs out. Puzzles get harder as you go. Three wrong moves and your run is over.";
        DurationPicker.Visibility = streak ? Visibility.Collapsed : Visibility.Visible;

        Bests.Children.Clear();
        if (streak) AddBest(_settings.StreakBest, "Best streak");
        else
        {
            AddBest(_settings.RaceBest180, "Best (3 min)");
            AddBest(_settings.RaceBest300, "Best (5 min)");
        }
        StartText.Text = _loading ? "Loading puzzles…" : "Start";
        StartButton.IsEnabled = !_loading;
        SignedOutNote.Visibility = AccountService.Current.IsSignedIn ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddBest(int value, string label)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = value.ToString(), FontSize = 28, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Opacity = 0.65, HorizontalAlignment = HorizontalAlignment.Center });
        Bests.Children.Add(panel);
    }

    // ------------------------------------------------------------------ run

    private async void OnStart(object sender, RoutedEventArgs e) => await StartAsync();

    private async Task StartAsync()
    {
        if (_loading) return;
        int gen = ++_generation;
        var run = new PuzzleRun(SelectedMode, _settings.RaceDuration);
        _run = run;
        _busy = false;
        _newBest = false;
        _loading = true;
        StartError.Visibility = Visibility.Collapsed;
        ShowStart();

        // Timed runs grab a big batch up front so the clock never waits on the network.
        await FetchAsync(run, run.Mode == RunMode.Timed ? 50 : 15);
        _loading = false;
        if (gen != _generation) return;
        if (run.Queued == 0)
        {
            _run = null;
            ShowStart();
            StartError.Text = "Couldn't load puzzles. Check your connection and try again.";
            StartError.Visibility = Visibility.Visible;
            return;
        }
        run.Start();
        ShowScreen(RunScreen);
        RenderRun(animate: false);
        _timer.Start();
        Board.Focus(FocusState.Programmatic);
    }

    /// <summary>Adds puzzles to the run: a batch from Lichess, or single puzzles if batches fail.</summary>
    private async Task FetchAsync(PuzzleRun run, int count)
    {
        if (_fetching) return;
        _fetching = true;
        try
        {
            int added = 0;
            try
            {
                added = run.Add(await Client.PuzzleBatchAsync("mix", count, run.Difficulty));
            }
            catch (LichessException)
            {
            }
            for (int i = 0; added == 0 && i < 4; i++)
            {
                try { added += run.Add([await Client.NextPuzzleAsync("mix", run.Difficulty)]); }
                catch (LichessException) { break; }
            }
            if (run.Mode == RunMode.Streak && added > 0) run.NextTier();
        }
        finally
        {
            _fetching = false;
        }

        // The run was waiting for puzzles.
        if (run == _run && run.Phase == RunPhase.Running && run.Current is null && !_busy)
        {
            run.NextPuzzle();
            RenderRun(animate: false);
        }
    }

    private void TopUp(PuzzleRun run)
    {
        if (run.NeedsMore) _ = FetchAsync(run, run.Mode == RunMode.Timed ? 20 : 15);
    }

    private async void OnBoardMove(object? sender, Move move)
    {
        if (_run is not PuzzleRun run || _busy || run.Current is not PuzzleSession s) return;
        int gen = _generation;
        var before = s.Line.Current;
        switch (run.Move(move))
        {
            case RunMoveResult.Correct:
                _busy = true;
                RenderRun(animate: true);
                await Task.Delay(220);
                if (gen != _generation || run.Phase != RunPhase.Running) return;
                run.PlayReply();
                if (s.Feedback == PuzzleFeedback.Solved)
                {
                    FlashResult(true);
                    RenderRun(animate: true);
                    await NextAfterAsync(run, gen, 250);
                    return;
                }
                _busy = false;
                RenderRun(animate: true);
                break;

            case RunMoveResult.Solved:
                FlashResult(true);
                _busy = true;
                RenderRun(animate: true);
                await NextAfterAsync(run, gen, 250);
                break;

            case RunMoveResult.Wrong:
                FlashResult(false);
                _busy = true;
                ShowWrongMove(before, move);
                await NextAfterAsync(run, gen, 450);
                break;

            case RunMoveResult.RunOver:
                FlashResult(false);
                _busy = true;
                ShowWrongMove(before, move);
                await Task.Delay(500);
                if (gen == _generation) ShowFinished(run);
                break;

            default:
                RenderRun(animate: false); // not accepted: put the piece back
                break;
        }
    }

    private void ShowWrongMove(Position before, Move move)
    {
        Board.Movable = null;
        Board.SetPosition(before.Play(move), move);
        Sounds.Error(); // after the move's own sound, which it replaces
        UpdatePanel();
    }

    private async Task NextAfterAsync(PuzzleRun run, int gen, int ms)
    {
        await Task.Delay(ms);
        if (gen != _generation || run.Phase != RunPhase.Running) return;
        run.NextPuzzle();
        _busy = false;
        RenderRun(animate: false);
        TopUp(run);
    }

    private async void FlashResult(bool ok)
    {
        Flash.BorderBrush = ok ? GreenBrush : RedBrush;
        await Task.Delay(300);
        Flash.BorderBrush = ClearBrush;
    }

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        if (_run is not PuzzleRun run || _busy || !run.Skip()) return;
        RenderRun(animate: false);
        TopUp(run);
    }

    private void OnEndRun(object sender, RoutedEventArgs e)
    {
        if (_run is PuzzleRun run) ShowFinished(run);
    }

    private void OnTick()
    {
        if (_run is not PuzzleRun run) return;
        if (run.CheckTime())
        {
            ShowFinished(run);
            return;
        }
        UpdateClock(run);
    }

    // ------------------------------------------------------------------ display

    private void RenderRun(bool animate)
    {
        if (_run is not PuzzleRun run) return;
        if (run.Current is PuzzleSession s)
        {
            Board.Orientation = s.PlayerColor;
            Board.SetPosition(s.Line.Current, s.Line.PlyCount > 0 ? s.Line.Moves[^1] : null, animate);
            Board.Movable = !_busy && s.IsPlayersTurn ? s.PlayerColor : null;
        }
        else
        {
            Board.Movable = null;
        }
        UpdatePanel();
    }

    private void UpdatePanel()
    {
        if (_run is not PuzzleRun run) return;
        bool streak = run.Mode == RunMode.Streak;
        UpdateClock(run);
        StreakIcon.Visibility = streak ? Visibility.Visible : Visibility.Collapsed;
        ScoreText.Text = run.Score.ToString();
        ScoreLabel.Text = streak ? "in a row" : "solved";

        StrikesPanel.Visibility = streak ? Visibility.Collapsed : Visibility.Visible;
        StrikesPanel.Children.Clear();
        for (int i = 0; i < PuzzleRun.MaxStrikes; i++)
        {
            bool struck = i < run.Strikes;
            StrikesPanel.Children.Add(new FontIcon
            {
                Glyph = struck ? "\uEB90" : "\uEA3A",
                FontSize = 22,
                Foreground = struck ? RedBrush : new SolidColorBrush(BoardTheme.Hex(0x808080)),
            });
        }
        SkipButton.Visibility = streak ? Visibility.Visible : Visibility.Collapsed;
        SkipButton.IsEnabled = !run.SkipUsed && !_busy && run.Current?.IsPlayersTurn == true;
        SkipText.Text = run.SkipUsed ? "Skip used" : "Skip this puzzle";

        if (run.Current is PuzzleSession s)
        {
            TaskText.Text = $"Find the best move for {(s.PlayerColor == ChessColor.White ? "White" : "Black")}.";
            RatingText.Text = $"Puzzle rating {s.Data.Puzzle.Rating}";
            WaitRing.IsActive = false;
            WaitRing.Visibility = Visibility.Collapsed;
        }
        else
        {
            TaskText.Text = _busy ? "" : "Loading more puzzles…";
            RatingText.Text = "";
            WaitRing.IsActive = !_busy;
            WaitRing.Visibility = _busy ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void UpdateClock(PuzzleRun run)
    {
        ClockText.Visibility = run.Mode == RunMode.Timed ? Visibility.Visible : Visibility.Collapsed;
        double left = run.SecondsLeft;
        ClockText.Text = LiveGameState.FormatClock(Math.Ceiling(left));
        ClockText.Foreground = left < 15 ? RedBrush : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
    }

    private void ShowFinished(PuzzleRun run)
    {
        Sounds.GameEnd();
        run.Finish();
        _timer.Stop();
        _busy = false;
        Flash.BorderBrush = ClearBrush;

        bool streak = run.Mode == RunMode.Streak;
        int best = streak ? _settings.StreakBest : run.DurationSeconds == 300 ? _settings.RaceBest300 : _settings.RaceBest180;
        if (run.Score > best)
        {
            if (streak) _settings.StreakBest = run.Score;
            else if (run.DurationSeconds == 300) _settings.RaceBest300 = run.Score;
            else _settings.RaceBest180 = run.Score;
            _newBest = true;
        }

        DoneTitle.Text = _newBest ? "New personal best!" : streak ? "Streak over" : "Run complete";
        DoneScore.Text = run.Score.ToString();
        DoneText.Text = streak ? "puzzles in a row" : $"puzzles solved in {run.DurationSeconds / 60} minutes";
        HighestText.Text = run.HighestSolved is int top ? $"Highest solved: {top}" : "";
        HighestText.Visibility = run.HighestSolved is null ? Visibility.Collapsed : Visibility.Visible;
        ResultsHint.Visibility = run.Results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ResultTiles.Children.Clear();
        foreach (var result in run.Results)
        {
            var content = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(new FontIcon { Glyph = result.Solved ? "\uE73E" : "\uE711", FontSize = 14, Foreground = result.Solved ? GreenBrush : RedBrush });
            content.Children.Add(new TextBlock { Text = result.Puzzle.Puzzle.Rating.ToString() });
            var tile = new Button
            {
                Content = content,
                Margin = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            ToolTipService.SetToolTip(tile, $"Puzzle #{result.Puzzle.Puzzle.Id}: open on the Analysis board");
            var puzzle = result.Puzzle;
            tile.Click += (_, _) => OpenInAnalysis(puzzle);
            ResultTiles.Children.Add(tile);
        }
        ShowScreen(DoneScreen);
    }

    /// <summary>Opens a puzzle at its starting position, with the solution as the main line.</summary>
    private static void OpenInAnalysis(PuzzleResponse puzzle)
    {
        PuzzleSession session;
        try { session = PuzzleSession.Create(puzzle); }
        catch (FormatException) { return; }
        var game = new Game(session.Line.Current);
        foreach (string uci in puzzle.Puzzle.Solution)
            if (!game.TryPlayUci(uci)) break;
        App.MainWindow?.OpenAnalysis(new AnalysisRequest(game, session.PlayerColor, $"Puzzle #{puzzle.Puzzle.Id}", AtEnd: false));
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        _run = null;
        ShowStart();
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || RunScreen.Visibility == Visibility.Visible) return;
        if (FocusManager.GetFocusedElement(XamlRoot) is Button) return; // Enter already clicks the focused button
        e.Handled = true;
        _ = StartAsync();
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double size = Math.Max(160, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight)));
        Board.Width = size;
        Board.Height = size;
        Flash.Width = size;
        Flash.Height = size;
    }
}

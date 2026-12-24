using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Controls;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.Puzzles;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// Lichess puzzles: by theme and difficulty, or the puzzle of the day. Moves are checked against
/// the solution, with hints, the solution, a streak counter, and results sent to Lichess when signed in.
/// </summary>
public sealed partial class PuzzlesPage : Page
{
    private readonly AppSettings _settings = AppSettings.Current;
    private PuzzleSession? _session;
    private string? _error;
    private bool _loading;
    private int _viewPly;
    private int _generation;   // bumped on every new puzzle, so delayed steps of an old one do nothing
    private bool _showingWrongMove;
    private bool _flipped;
    private bool _ready;
    private int _streak;

    public PuzzlesPage()
    {
        InitializeComponent();
        var nextPuzzle = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.N, Modifiers = Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift };
        nextPuzzle.Invoked += (sender, e) => { e.Handled = true; _ = LoadAsync(); };
        KeyboardAccelerators.Add(nextPuzzle); // Ctrl+Shift+N: next puzzle
        Board.AllowShapes = true;
        Board.MovePlayed += OnBoardMove;
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);

        string group = "";
        foreach (var (id, name, g) in PuzzleThemes.All)
        {
            if (g != group && g.Length > 0)
            {
                group = g;
                ThemeBox.Items.Add(new ComboBoxItem
                {
                    Content = new TextBlock { Text = g.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.6 },
                    IsEnabled = false,
                });
            }
            ThemeBox.Items.Add(new ComboBoxItem { Content = name, Tag = id });
            if (id == _settings.PuzzleTheme) ThemeBox.SelectedIndex = ThemeBox.Items.Count - 1;
        }
        if (ThemeBox.SelectedIndex < 0) ThemeBox.SelectedIndex = 0;

        foreach (string d in PuzzleThemes.Difficulties)
        {
            DifficultyBox.Items.Add(new ComboBoxItem { Content = char.ToUpperInvariant(d[0]) + d[1..], Tag = d });
            if (d == _settings.PuzzleDifficulty) DifficultyBox.SelectedIndex = DifficultyBox.Items.Count - 1;
        }
        if (DifficultyBox.SelectedIndex < 0) DifficultyBox.SelectedIndex = 2;
        _ready = true;
        Render(animate: false);
    }

    private static LichessClient Client => AccountService.Current.Client;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_session is null && !_loading) _ = LoadAsync();
        Board.Focus(FocusState.Programmatic);
    }

    // ------------------------------------------------------------------ loading

    private async Task LoadAsync(bool daily = false)
    {
        int gen = ++_generation;
        _loading = true;
        _error = null;
        _showingWrongMove = false;
        _flipped = false;
        Render(animate: false);
        try
        {
            var data = daily ? await Client.DailyPuzzleAsync() : await NextFromQueueAsync();
            if (gen != _generation) return;
            _seen.Add(data.Puzzle.Id);
            _session = PuzzleSession.Create(data);
        }
        catch (Exception ex) when (ex is LichessException or FormatException)
        {
            if (gen != _generation) return;
            _session = null;
            _error = ex is LichessException le ? le.ShortMessage : ex.Message;
        }
        finally
        {
            if (gen == _generation) _loading = false;
        }
        if (gen != _generation) return;

        if (_session is null)
        {
            Render(animate: false);
            return;
        }
        // Show the position before the opponent's last move, then play it in.
        _viewPly = Math.Max(0, _session.StartPly - 1);
        Render(animate: false);
        await Task.Delay(500);
        if (gen != _generation || _viewPly != _session.StartPly - 1) return;
        _viewPly = _session.StartPly;
        Render(animate: true);
    }

    // Puzzles come in batches so Skip can move on without recording a loss (/api/puzzle/next
    // would hand back the same puzzle until it is played).
    private readonly Queue<PuzzleResponse> _queue = new();
    private readonly HashSet<string> _seen = [];
    private string _queueKey = "";

    private async Task<PuzzleResponse> NextFromQueueAsync()
    {
        string key = _settings.PuzzleTheme + "/" + _settings.PuzzleDifficulty;
        if (key != _queueKey)
        {
            _queue.Clear();
            _queueKey = key;
        }
        while (_queue.TryDequeue(out var queued))
            if (!_seen.Contains(queued.Puzzle.Id)) return queued;

        var batch = await Client.PuzzleBatchAsync(_settings.PuzzleTheme, 15, _settings.PuzzleDifficulty);
        if (_queueKey != key) _queue.Clear(); // the theme changed while loading
        var fresh = batch.Where(p => !_seen.Contains(p.Puzzle.Id)).ToList();
        foreach (var p in fresh.Count > 0 ? fresh : batch) _queue.Enqueue(p);
        if (_queue.TryDequeue(out var next)) return next;
        // An empty batch (rare): fall back to Lichess's own pick.
        return await Client.NextPuzzleAsync(_settings.PuzzleTheme, _settings.PuzzleDifficulty);
    }

    // ------------------------------------------------------------------ moves

    private bool AtLiveEnd => _session is not null && _viewPly == _session.Line.PlyCount;

    private async void OnBoardMove(object? sender, Move move)
    {
        if (_session is not PuzzleSession s) return;

        if (s.IsFinished)
        {
            // After the puzzle, trying other moves opens them on the Analysis board.
            var game = CopyLine(s.Line, _viewPly);
            game.Play(move);
            App.MainWindow?.OpenAnalysis(new AnalysisRequest(game, BoardOrientation, $"Puzzle #{s.Id}", AtEnd: true));
            Render(animate: false);
            return;
        }
        if (!AtLiveEnd) return;

        int gen = _generation;
        var before = s.Line.Current;
        switch (s.TryMove(move))
        {
            case PuzzleMoveResult.Wrong:
                _streak = 0;
                _showingWrongMove = true;
                Board.Movable = null;
                Board.SetPosition(before.Play(move), move);
                Sounds.Error(); // after the move's own sound, which it replaces
                UpdatePanel();
                await Task.Delay(600);
                if (gen != _generation) return;
                _showingWrongMove = false;
                Render(animate: false);
                break;

            case PuzzleMoveResult.Correct:
                _viewPly = s.Line.PlyCount;
                Render(animate: true);
                await Task.Delay(450);
                if (gen != _generation || s.PlayReply() is null) return;
                _viewPly = s.Line.PlyCount;
                if (s.IsFinished) Finish(s);
                Render(animate: true);
                break;

            case PuzzleMoveResult.Solved:
                _viewPly = s.Line.PlyCount;
                Finish(s);
                Render(animate: true);
                break;

            default:
                Render(animate: false); // not accepted: put the piece back
                break;
        }
    }

    private void Finish(PuzzleSession s)
    {
        _streak = s.Won ? _streak + 1 : 0;
        _ = SubmitAsync(s.Id, s.Won);
    }

    private static async Task SubmitAsync(string id, bool win)
    {
        if (!AccountService.Current.IsSignedIn) return;
        try { await Client.SubmitPuzzleAsync(id, win); }
        catch (LichessException) { } // the result just doesn't count; not worth interrupting the next puzzle
    }

    private void OnHint()
    {
        if (_session?.ShowHint() is null) return;
        _streak = 0;
        Render(animate: false);
    }

    private async void OnSolution()
    {
        if (_session is not PuzzleSession s || s.IsFinished) return;
        int gen = _generation;
        _streak = 0;
        _showingWrongMove = false;
        _viewPly = s.Line.PlyCount;
        bool first = true;
        while (gen == _generation)
        {
            if (!first) await Task.Delay(550);
            first = false;
            if (gen != _generation || s.RevealNext() is null) break;
            _viewPly = s.Line.PlyCount;
            Render(animate: true);
        }
        if (gen != _generation) return;
        Render(animate: false);
        _ = SubmitAsync(s.Id, win: false);
    }

    private static Game CopyLine(Game line, int plies)
    {
        var game = new Game(line.StartPosition);
        for (int i = 0; i < plies && i < line.Moves.Count; i++) game.Play(line.Moves[i]);
        return game;
    }

    // ------------------------------------------------------------------ display

    private ChessColor BoardOrientation =>
        _session is null ? ChessColor.White : (_flipped ? _session.PlayerColor.Opposite() : _session.PlayerColor);

    private void Render(bool animate)
    {
        if (_session is PuzzleSession s)
        {
            Board.Orientation = BoardOrientation;
            int ply = Math.Clamp(_viewPly, 0, s.Line.PlyCount);
            Board.SetPosition(s.Line.Positions[ply], ply > 0 ? s.Line.Moves[ply - 1] : null, animate);
            Board.Hint = AtLiveEnd ? s.Hint : null;
            Board.Movable = _showingWrongMove ? null
                : s.IsFinished ? s.Line.Positions[ply].SideToMove
                : s.IsPlayersTurn && AtLiveEnd ? s.PlayerColor
                : null;
        }
        else
        {
            Board.Movable = null;
            Board.Hint = null;
        }
        UpdatePanel();
    }

    private void UpdatePanel()
    {
        var s = _session;
        string side = s?.PlayerColor == ChessColor.Black ? "Black" : "White";
        var (glyph, title, text, color) = _loading ? ("", "Loading puzzle…", "", Neutral)
            : _error is string err ? ("", "Couldn't load a puzzle", err, Orange)
            : s is null ? ("", "Loading puzzle…", "", Neutral)
            : _showingWrongMove || s.Feedback == PuzzleFeedback.Wrong && s.IsPlayersTurn
                ? ("", "That's not the move!", "Try something else.", Red)
            : s.Feedback switch
            {
                PuzzleFeedback.Correct => ("", "Best move!", "Keep going…", Green),
                PuzzleFeedback.Solved => ("", s.Failed ? "Puzzle complete" : "Success!", s.Failed ? "Solved with help." : "You solved it.", Green),
                PuzzleFeedback.SolutionShown => ("", "Solution", "Here's how it goes.", Orange),
                _ => ("", "Your turn", $"Find the best move for {side}.", Neutral),
            };
        FeedbackIcon.Glyph = glyph;
        FeedbackIcon.Foreground = new SolidColorBrush(color);
        FeedbackTitle.Text = title;
        FeedbackText.Text = text;
        FeedbackText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FeedbackCard.Background = new SolidColorBrush(color with { A = 0x22 });

        bool finished = s?.IsFinished == true;
        InfoCard.Visibility = s is null || _loading ? Visibility.Collapsed : Visibility.Visible;
        if (s is not null)
        {
            var p = s.Data.Puzzle;
            PuzzleTitle.Text = $"Puzzle #{p.Id}";
            RatingText.Text = $"Rating: {(finished ? p.Rating.ToString() : "hidden until solved")}";
            PlaysText.Text = p.Plays is int plays ? $"Played {plays:N0} times" : "";
            PlaysText.Visibility = p.Plays is null ? Visibility.Collapsed : Visibility.Visible;
            var players = s.Data.Game.Players;
            PlayersText.Text = players is { Count: 2 }
                ? string.Join(" vs ", players.Select(x => $"{(x.Title is { Length: > 0 } t ? t + " " : "")}{x.Name ?? "?"} ({x.Rating?.ToString() ?? "?"})"))
                : "";
            PlayersText.Visibility = PlayersText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ThemesText.Text = finished && p.Themes is { Count: > 0 } themes ? string.Join(" · ", themes.Select(PuzzleThemes.Pretty)) : "";
            ThemesText.Visibility = ThemesText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        StreakPanel.Visibility = _streak > 1 ? Visibility.Visible : Visibility.Collapsed;
        StreakText.Text = $"{_streak} solved in a row";
        SignedOutText.Visibility = AccountService.Current.IsSignedIn ? Visibility.Collapsed : Visibility.Visible;
        StatsButton.IsEnabled = AccountService.Current.IsSignedIn;

        NavRow.Visibility = finished ? Visibility.Visible : Visibility.Collapsed;
        RenderActions(s, finished);
    }

    private void RenderActions(PuzzleSession? s, bool finished)
    {
        Actions.Children.Clear();
        if (finished)
        {
            var next = ActionButton("", "Next puzzle", accent: true, (_, _) => _ = LoadAsync());
            ToolTipService.SetToolTip(next, "Enter");
            Actions.Children.Add(next);
            Actions.Children.Add(ActionButton("", "Analyze", accent: false, (_, _) => OnAnalyze()));
        }
        else if (_error is not null && !_loading)
        {
            Actions.Children.Add(ActionButton("", "Retry", accent: true, (_, _) => _ = LoadAsync()));
        }
        else
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var hint = ActionButton("", "Hint", accent: false, (_, _) => OnHint());
            hint.IsEnabled = s is not null && !_loading && s.IsPlayersTurn && AtLiveEnd && s.Hint is null;
            var solution = ActionButton("", "Solution", accent: false, (_, _) => OnSolution());
            solution.IsEnabled = s is not null && !_loading;
            Grid.SetColumn(solution, 1);
            row.Children.Add(hint);
            row.Children.Add(solution);
            Actions.Children.Add(row);
            var skip = ActionButton("", "Skip", accent: false, (_, _) => _ = LoadAsync());
            skip.IsEnabled = !_loading;
            Actions.Children.Add(skip);
        }
    }

    private static Button ActionButton(string glyph, string text, bool accent, RoutedEventHandler click)
    {
        var content = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
        content.Children.Add(new TextBlock { Text = text });
        var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 8) };
        if (accent) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        button.Click += click;
        return button;
    }

    private static readonly Windows.UI.Color Neutral = BoardTheme.Hex(0x7A7A7A);
    private static readonly Windows.UI.Color Green = BoardTheme.Hex(0x4C9A2A);
    private static readonly Windows.UI.Color Red = BoardTheme.Hex(0xC8463C);
    private static readonly Windows.UI.Color Orange = BoardTheme.Hex(0xE08A1E);

    // ------------------------------------------------------------------ navigation and tools

    private void GoTo(int ply)
    {
        if (_session is not PuzzleSession s || !s.IsFinished) return;
        int target = Math.Clamp(ply, 0, s.Line.PlyCount);
        if (target == _viewPly) return;
        bool animate = Math.Abs(target - _viewPly) == 1;
        _viewPly = target;
        Render(animate);
    }

    private void OnFirst(object sender, RoutedEventArgs e) => GoTo(_session?.StartPly ?? 0);

    private void OnPrevious(object sender, RoutedEventArgs e) => GoTo(_viewPly - 1);

    private void OnNext(object sender, RoutedEventArgs e) => GoTo(_viewPly + 1);

    private void OnLast(object sender, RoutedEventArgs e) => GoTo(int.MaxValue);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox or ComboBox) return;
        switch (e.Key)
        {
            case VirtualKey.Left: GoTo(_viewPly - 1); break;
            case VirtualKey.Right: GoTo(_viewPly + 1); break;
            case VirtualKey.Home: GoTo(_session?.StartPly ?? 0); break;
            case VirtualKey.End: GoTo(int.MaxValue); break;
            case VirtualKey.F:
                _flipped = !_flipped;
                Render(animate: false);
                break;
            case VirtualKey.Enter when _session?.IsFinished == true:
                _ = LoadAsync();
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnAnalyze()
    {
        if (_session is not PuzzleSession s) return;
        App.MainWindow?.OpenAnalysis(new AnalysisRequest(CopyLine(s.Line, s.Line.PlyCount), BoardOrientation, $"Puzzle #{s.Id}", AtEnd: true));
    }

    private void OnDaily(object sender, RoutedEventArgs e) => _ = LoadAsync(daily: true);

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is not ComboBoxItem { Tag: string id } || id == _settings.PuzzleTheme) return;
        _settings.PuzzleTheme = id;
        if (_ready) _ = LoadAsync();
    }

    private void OnDifficultyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DifficultyBox.SelectedItem is not ComboBoxItem { Tag: string d } || d == _settings.PuzzleDifficulty) return;
        _settings.PuzzleDifficulty = d;
        if (_ready) _ = LoadAsync();
    }

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e)
    {
        if (_session is PuzzleSession s) await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/training/{s.Id}"));
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double size = Math.Max(160, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight)));
        Board.Width = size;
        Board.Height = size;
    }

    // ------------------------------------------------------------------ stats

    private async void OnStats(object sender, RoutedEventArgs e)
    {
        var periods = new SegmentedControl { Items = ["7 days", "30 days", "90 days"], SelectedIndex = 1 };
        var body = new StackPanel { Spacing = 8 };
        var root = new StackPanel { Spacing = 14, Width = 560 };
        root.Children.Add(periods);
        root.Children.Add(new ScrollViewer { Content = body, MaxHeight = 440 });

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Puzzle stats",
            Content = root,
            CloseButtonText = "Done",
            DefaultButton = ContentDialogButton.Close,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 640.0;

        int request = 0;
        async Task ShowAsync()
        {
            int days = periods.SelectedIndex switch { 0 => 7, 2 => 90, _ => 30 };
            int mine = ++request;
            body.Children.Clear();
            body.Children.Add(new ProgressRing { IsActive = true, HorizontalAlignment = HorizontalAlignment.Left });
            PuzzleDashboard? dashboard;
            try { dashboard = await Client.PuzzleDashboardAsync(days); }
            catch (LichessException ex)
            {
                if (mine != request) return;
                body.Children.Clear();
                body.Children.Add(new TextBlock { Text = ex.ShortMessage, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Red) });
                return;
            }
            if (mine != request) return;
            body.Children.Clear();
            if (dashboard is null || dashboard.Global.Nb == 0)
            {
                body.Children.Add(new TextBlock
                {
                    Text = $"No rated puzzles in the last {days} days. Solve some while signed in and your results by theme will show here.",
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.7,
                });
                return;
            }
            RenderDashboard(body, dashboard, dialog);
        }
        periods.SelectionChanged += (_, _) => _ = ShowAsync();
        _ = ShowAsync();
        await dialog.ShowOneAsync();
    }

    private void RenderDashboard(StackPanel body, PuzzleDashboard d, ContentDialog dialog)
    {
        var totals = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 28, Margin = new Thickness(0, 0, 0, 8) };
        void Stat(string value, string label)
        {
            var s = new StackPanel();
            s.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeights.Bold });
            s.Children.Add(new TextBlock { Text = label, Opacity = 0.65, FontSize = 12 });
            totals.Children.Add(s);
        }
        Stat(d.Global.Nb.ToString(), "puzzles");
        Stat($"{Math.Round(d.Global.WinRate * 100)}%", "solved");
        Stat(d.Global.Performance.ToString(), "performance");
        Stat(d.Global.PuzzleRatingAvg.ToString(), "avg. puzzle rating");
        body.Children.Add(totals);

        var themes = (d.Themes ?? []).OrderByDescending(t => t.Value.Results.Nb).ToList();
        if (themes.Count == 0) return;
        body.Children.Add(new TextBlock { Text = "By theme (the weakest are the best to practise)", FontWeight = FontWeights.SemiBold });
        foreach (var (key, t) in themes)
        {
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void Add(FrameworkElement el, int col) { Grid.SetColumn(el, col); el.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(el); }
            Add(new TextBlock { Text = t.Theme, TextTrimming = TextTrimming.CharacterEllipsis }, 0);
            Add(new TextBlock { Text = t.Results.Nb.ToString(), Opacity = 0.65, HorizontalAlignment = HorizontalAlignment.Right }, 1);
            Add(new ProgressBar { Value = t.Results.WinRate * 100, Maximum = 100 }, 2);
            Add(new TextBlock { Text = $"{Math.Round(t.Results.WinRate * 100)}%", HorizontalAlignment = HorizontalAlignment.Right }, 3);
            var practise = new Button { Content = "Practise", Padding = new Thickness(10, 3, 10, 4) };
            practise.IsEnabled = PuzzleThemes.All.Any(x => x.Id == key);
            practise.Click += (_, _) =>
            {
                dialog.Hide();
                SelectTheme(key);
            };
            Add(practise, 4);
            body.Children.Add(row);
        }
    }

    private void SelectTheme(string id)
    {
        for (int i = 0; i < ThemeBox.Items.Count; i++)
        {
            if (ThemeBox.Items[i] is ComboBoxItem { Tag: string tag } && tag == id)
            {
                ThemeBox.SelectedIndex = i; // loads a puzzle through OnThemeChanged
                if (_settings.PuzzleTheme == id) _ = LoadAsync();
                return;
            }
        }
    }
}

using NativeLichess.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// Free analysis: play moves for both sides, step through them, flip, import/export FEN and PGN.
/// Playing a different move in the middle of the line replaces the rest of the line.
/// </summary>
public sealed partial class AnalysisPage : Page
{
    private Game _game = new();
    private int _ply;

    public AnalysisPage()
    {
        InitializeComponent();
        // Keep the line you were analysing when you visit another section and come back.
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        Board.MovePlayed += OnMovePlayed;
        Moves.PlySelected += (_, ply) => GoTo(ply);
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
        Loaded += (_, _) =>
        {
            Board.Focus(FocusState.Programmatic);
            PlayService.Current.PropertyChanged += OnPlayChanged;
            UpdateEvalVisibility();
            UpdateEval();
        };
        Unloaded += (_, _) =>
        {
            CancelEvalFetch();
            StopLive();
            if (Drilling) StopDrill();
            // Leaving the page: shut the engine down (a new one starts when the board is shown again).
            if (_live is LiveAnalyser live)
            {
                _live = null;
                _ = live.DisposeAsync().AsTask();
            }
            _explorerFetch?.Cancel();
            PlayService.Current.PropertyChanged -= OnPlayChanged;
        };
        EvalToggle.IsOn = AppSettings.Current.CloudEval;
        UpdateEngineMenuItem();
        _liveTimer.Tick += (_, _) => RenderLive();
        Tabs.Items = ["Moves", "Explorer", "Review"];
        Tabs.SelectedIndex = 0;
        Tabs.SelectionChanged += (_, _) => ShowTab();
        DepthPicker.Items = ["Fast", "Normal", "Deep"];
        DepthPicker.SelectedIndex = Math.Clamp(AppSettings.Current.ReviewDepth, 0, 2);
        DepthPicker.SelectionChanged += (_, i) => { AppSettings.Current.ReviewDepth = i; UpdateReviewPanel(); };
        Moves.Annotation = MoveAnnotation;
        InitExplorer();
        InitExtras();
        Graph.PlySelected += (_, ply) => GoTo(ply);
        UpdateEvalVisibility();
        Refresh(animate: false);
    }

    /// <summary>Opens a game sent from another section (a finished live game, for example).</summary>
    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PgnFileRequest file)
        {
            _ = OpenPgnFileAsync(file.Path);
            return;
        }
        if (e.Parameter is not AnalysisRequest request) return;
        CancelReview();
        _review = null;
        _game = request.Game;
        _ply = request.AtEnd ? _game.PlyCount : 0;
        Board.Orientation = request.Orientation;
        TitleText.Text = request.Title ?? "Analysis board";
        Message.IsOpen = false;
        Refresh(animate: false);
        if (request.Review)
        {
            Tabs.SelectedIndex = ReviewTab;
            ShowTab();
            _ = StartReviewAsync();
        }
    }

    /// <summary>Engine help (cloud eval and arrows) is off while a game against a person is running.</summary>
    private static bool EngineLocked => PlayService.Current.EngineLocked;

    private void OnPlayChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlayService.EngineLocked)) return;
        if (EngineLocked) CancelReview();
        UpdateEvalVisibility();
        UpdateEval();
        UpdateReview();
        UpdateExplorer();
    }

    private void UpdateEvalVisibility()
    {
        EvalToggle.IsEnabled = !EngineLocked;
        bool show = !EngineLocked && !Drilling && (AppSettings.Current.CloudEval || ReviewEvalHere is not null);
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (EvalBar.Visibility == visibility) return;
        EvalBar.Visibility = visibility;
        LayoutBoard();
    }

    private Position Current => _game.Positions[_ply];

    private Move? LastMove => _ply > 0 ? _game.Moves[_ply - 1] : null;

    /// <summary>The board is square: as large as the space left of the side panel allows.</summary>
    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e) => LayoutBoard();

    private void LayoutBoard()
    {
        double barSpace = EvalBar.Visibility == Visibility.Visible ? EvalBar.Width + 10 : 0;
        double players = 2 * 44 + 2 * 6;
        double size = Math.Max(160, Math.Floor(Math.Min(BoardHost.ActualWidth - barSpace, BoardHost.ActualHeight - players)));
        Board.Width = size;
        Board.Height = size;
        EvalBar.Height = size;
        TopBar.Width = size;
        BottomBar.Width = size;
    }

    private void FlipBoard()
    {
        Board.Flip();
        UpdatePlayers();
        UpdateEval();
    }

    /// <summary>The players from the PGN headers (or just "White" and "Black"), with the material on the board.</summary>
    private void UpdatePlayers()
    {
        var bottom = Board.Orientation;
        TopBar.SetPlayer(PlayerFromHeaders(bottom.Opposite()), bottom.Opposite());
        BottomBar.SetPlayer(PlayerFromHeaders(bottom), bottom);
        TopBar.SetMaterial(Current, bottom.Opposite());
        BottomBar.SetMaterial(Current, bottom);
    }

    private BoardPlayer PlayerFromHeaders(ChessColor color)
    {
        string side = color == ChessColor.White ? "White" : "Black";
        string? Header(string key) => _game.Headers.TryGetValue(key, out var v) && v is { Length: > 0 } && v != "?" && v != "-" ? v : null;
        int? rating = int.TryParse(Header(side + "Elo"), out int r) ? r : null;
        return new BoardPlayer(null, Header(side) ?? side, Header(side + "Title"), rating, null, null);
    }

    private void OnMovePlayed(object? sender, Move move)
    {
        if (Drilling)
        {
            TryDrillMove(move);
            return;
        }
        if (_ply < _game.PlyCount && _game.Moves[_ply] == move)
        {
            _ply++;
        }
        else
        {
            _game.TruncateTo(_ply);
            _game.Play(move);
            _ply = _game.PlyCount;
        }
        Refresh(animate: true);
    }

    private void GoTo(int ply)
    {
        if (Drilling) return; // the drill decides the position; Stop leaves it
        ply = Math.Clamp(ply, 0, _game.PlyCount);
        if (ply == _ply) return;
        bool forwardOne = ply == _ply + 1;
        _ply = ply;
        Refresh(animate: forwardOne);
    }

    private void Refresh(bool animate)
    {
        var position = Current;
        Board.SetPosition(position, LastMove, animate);
        Board.Movable = position.SideToMove;
        UpdatePlayers();
        StatusText.Text = StatusFor(position);
        UpdateEval();
        UpdateReview(); // also shows the moves
        UpdateExplorer();
        RenderDrill(animate: false);
    }

    // ------------------------------------------------------------------ cloud evaluation

    private const int MaxCachedEvals = 500;
    private readonly Dictionary<string, CloudEval?> _evalCache = [];
    private CancellationTokenSource? _evalFetch;

    private static LichessClient Client => AccountService.Current.Client;

    private bool WhiteAtBottom => Board.Orientation == ChessColor.White;

    /// <summary>
    /// Shows the evaluation of the current position: live Stockfish when it's installed, otherwise the Lichess
    /// cloud evaluation (from the cache or from Lichess).
    /// </summary>
    private void UpdateEval()
    {
        CancelEvalFetch();
        var position = Current;
        EvalSource.Text = UseLocalEngine ? _live?.EngineName ?? "Stockfish" : "Cloud analysis";
        SetBestMove(null);

        if (Drilling)
        {
            // No engine help while finding the better move.
            StopLive();
            _cloudArrows = []; ApplyArrows();
            ShowEvalSummary("?", "Hidden while you find a better move");
            PvList.Children.Clear();
            return;
        }

        if (EngineLocked)
        {
            StopLive();
            _cloudArrows = []; ApplyArrows();
            ShowEvalSummary("–", "Off while you're playing a game against a person.");
            PvList.Children.Clear();
            return;
        }

        if (!AppSettings.Current.CloudEval)
        {
            StopLive();
            _cloudArrows = []; ApplyArrows();
            ShowEvalSummary("–", "Off");
            PvList.Children.Clear();
            return;
        }

        if (position.IsCheckmate || position.IsStalemate || position.IsInsufficientMaterial)
        {
            StopLive();
            _cloudArrows = []; ApplyArrows();
            PvList.Children.Clear();
            bool mate = position.IsCheckmate;
            bool whiteWon = mate && position.SideToMove == ChessColor.Black;
            EvalBar.Set(mate ? (whiteWon ? 1 : 0) : 0.5, WhiteAtBottom);
            ShowEvalSummary(mate ? (whiteWon ? "1-0" : "0-1") : "½-½", "Game over");
            return;
        }

        if (UseLocalEngine)
        {
            if (_reviewRun is not null)
            {
                // Game Review has the engine's attention; its evaluation shows on the bar.
                StopLive();
                _cloudArrows = []; ApplyArrows();
                PvList.Children.Clear();
                ShowEvalSummary("…", "Paused while Game Review runs");
                return;
            }
            StartLive(position);
            return;
        }
        StopLive();

        string fen = position.ToFen();
        if (_evalCache.TryGetValue(fen, out var cached))
        {
            ShowEval(position, cached);
            return;
        }

        // Keep the bar where it is while loading, so stepping through moves doesn't make it jump.
        _cloudArrows = []; ApplyArrows();
        PvList.Children.Clear();
        ShowEvalSummary("…", "Looking up cloud analysis…");
        var cts = new CancellationTokenSource();
        _evalFetch = cts;
        _ = FetchEvalAsync(position, fen, cts.Token);
    }

    private async Task FetchEvalAsync(Position position, string fen, CancellationToken ct)
    {
        try
        {
            await Task.Delay(250, ct); // wait until the user stops stepping through moves
            var eval = await Client.CloudEvalAsync(fen, multiPv: 3, chess960: position.IsChess960, ct);
            if (_evalCache.Count >= MaxCachedEvals) _evalCache.Clear();
            _evalCache[fen] = eval;
            if (!ct.IsCancellationRequested) ShowEval(position, eval);
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException ex)
        {
            if (ct.IsCancellationRequested) return;
            ShowEvalSummary("–", ex.StatusCode == 429 ? "Lichess is busy. Try again in a minute." : ex.Message);
            SetBar(0.5);
        }
    }

    private void CancelEvalFetch()
    {
        _evalFetch?.Cancel();
        _evalFetch?.Dispose();
        _evalFetch = null;
    }

    private void ShowEval(Position position, CloudEval? eval)
    {
        PvList.Children.Clear();
        if (eval is null || eval.Pvs.Count == 0)
        {
            _cloudArrows = []; ApplyArrows();
            SetBar(0.5);
            ShowEvalSummary("–", "No cloud analysis for this position.");
            return;
        }

        var best = eval.Pvs[0];
        SetBar(best.WhiteShare);
        SetBestMove(best.UciMoves.Length > 0 ? position.ParseUci(best.UciMoves[0]) : null);
        string nodes = eval.Knodes is long k ? $" · {FormatNodes(k)} nodes" : "";
        ShowEvalSummary(best.Label, eval.Depth is int d ? $"Depth {d}{nodes}" : "Lichess cloud");

        var arrows = new List<(int From, int To)>();
        foreach (var pv in eval.Pvs)
        {
            var first = pv.UciMoves.Length > 0 ? position.ParseUci(pv.UciMoves[0]) : null;
            if (first is not Move move) continue;
            if (arrows.Count < 2) arrows.Add((move.From, move.To));
            PvList.Children.Add(PvRow(pv.Label, pv.UciMoves, position, move));
        }
        _cloudArrows = arrows; ApplyArrows();
    }

    private Button PvRow(string label, IReadOnlyList<string> uciMoves, Position position, Move first)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        var line = new TextBlock
        {
            Text = position.SanLine(uciMoves, limit: 12),
            Opacity = 0.75,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        Grid.SetColumn(line, 1);
        grid.Children.Add(line);

        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(6, 3, 6, 3),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(button, position.SanLine(uciMoves) + "\n\nClick to play the first move.");
        button.Click += (_, _) => OnMovePlayed(this, first);
        return button;
    }

    private void ShowEvalSummary(string eval, string detail)
    {
        EvalText.Text = eval;
        EvalDetail.Text = detail;
        ToolTipService.SetToolTip(EvalBar, eval);
    }

    private static string FormatNodes(long knodes) =>
        knodes >= 1_000_000 ? $"{knodes / 1_000_000.0:0.#}B" : knodes >= 1000 ? $"{knodes / 1000.0:0.#}M" : $"{knodes}k";

    private void OnEvalToggled(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.CloudEval = EvalToggle.IsOn;
        _engineFailed = false; // turning it back on tries Stockfish again
        UpdateEngineMenuItem();
        UpdateEvalVisibility();
        UpdateEval();
    }

    // ------------------------------------------------------------------ live Stockfish

    private LiveAnalyser? _live;
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string? _liveFen;
    private LiveAnalysisOptions? _liveOptions;
    private long _shownVersion = -1;
    private bool _engineFailed;

    /// <summary>Live analysis uses Stockfish when it's installed (and hasn't failed); otherwise the cloud.</summary>
    private bool UseLocalEngine => EngineInstalled && !_engineFailed;

    /// <summary>The options live analysis searches with.</summary>
    private static LiveAnalysisOptions LiveOptions() =>
        EngineSettings.Options(AppSettings.Current.EngineLines, AppSettings.Current.EngineDepth, AppSettings.Current.EngineThreads, Environment.ProcessorCount);

    /// <summary>Analyses the position, unless that search is already running (or done) with the same options.</summary>
    private void StartLive(Position position)
    {
        string fen = position.ToFen();
        var options = LiveOptions();
        _live ??= new LiveAnalyser(UciEngine.DefaultPath);
        _shownVersion = -1;
        if (fen == _liveFen && options == _liveOptions && _live.IsSearching)
        {
            RenderLive(); // same search: just redraw (after a flip, say)
            _liveTimer.Start();
            return;
        }
        _liveFen = fen;
        _liveOptions = options;
        // Keep the bar where it is until the first lines come in, so stepping through moves doesn't make it jump.
        _cloudArrows = []; ApplyArrows();
        PvList.Children.Clear();
        ShowEvalSummary("…", "Stockfish is thinking…");
        _live.Analyse(position, options);
        _liveTimer.Start();
    }

    private void StopLive()
    {
        _liveTimer.Stop();
        _live?.Stop();
        _liveFen = null;
    }

    /// <summary>Shows the newest engine lines, a few times a second while the search runs.</summary>
    private void RenderLive()
    {
        if (_live is null) return;
        if (_live.Error is string error)
        {
            _engineFailed = true;
            StopLive();
            Show("Stockfish couldn't run (" + error + "). Showing Lichess cloud analysis instead.", InfoBarSeverity.Warning);
            UpdateEval();
            return;
        }
        var analysis = _live.Latest;
        var position = Current;
        if (analysis is null || analysis.Fen != _liveFen || analysis.Fen != position.ToFen() || analysis.Version == _shownVersion) return;
        _shownVersion = analysis.Version;
        if (_live.EngineName is string name) EvalSource.Text = name;

        PvList.Children.Clear();
        var arrows = new List<(int From, int To)>();
        foreach (var line in analysis.Result.Lines)
        {
            if (line.Pv.Count == 0 || position.ParseUci(line.Pv[0]) is not Move move) continue;
            if (arrows.Count < 2) arrows.Add((move.From, move.To));
            PvList.Children.Add(PvRow(line.Score.Label, line.Pv, position, move));
        }
        if (analysis.Top is EngineLine top)
        {
            SetBar(top.Score.WhiteWin / 100);
            SetBestMove(top.Pv.Count > 0 ? position.ParseUci(top.Pv[0]) : null);
            string depth = analysis.Finished || analysis.TargetDepth is not int target ? $"Depth {top.Depth}" : $"Depth {top.Depth}/{target}";
            ShowEvalSummary(top.Score.Label, depth);
        }
        _cloudArrows = arrows; ApplyArrows();
        if (analysis.Finished) _liveTimer.Stop();
    }

    // ------------------------------------------------------------------ play best move

    private Move? _bestMove;
    private string? _bestMoveFen;

    /// <summary>Remembers the engine's (or the cloud's) best move for the position on the board.</summary>
    private void SetBestMove(Move? move)
    {
        _bestMove = move;
        _bestMoveFen = move is null ? null : Current.ToFen();
        BestMoveButton.IsEnabled = move is not null && !EngineLocked;
    }

    private void OnPlayBestMove(object sender, RoutedEventArgs e)
    {
        // Only for the position it was found in, and never while engine help is locked.
        if (EngineLocked || _bestMove is not Move move || _bestMoveFen != Current.ToFen()) return;
        OnMovePlayed(this, move);
    }

    // ------------------------------------------------------------------ game review

    private static readonly int[] ReviewMoveTimes = [150, 400, 1000];
    private GameReview? _review;
    private CancellationTokenSource? _reviewRun;
    private IReadOnlyList<(int From, int To)> _cloudArrows = [];

    private static bool EngineInstalled => File.Exists(UciEngine.DefaultPath);

    /// <summary>How many plies of the review still match the moves on the board.</summary>
    private int ReviewedPlies => _review?.MatchingPlies(_game) ?? 0;

    /// <summary>The review's evaluation of the position on the board, if it has one.</summary>
    private PositionEval? ReviewEvalHere =>
        _review is GameReview r && !EngineLocked && _ply <= ReviewedPlies ? r.Eval(_ply) : null;

    /// <summary>The label of the move that led to the position on the board.</summary>
    private MoveLabel? LabelHere => _review is GameReview r && !EngineLocked && _ply > 0 && _ply <= ReviewedPlies ? r.Label(_ply - 1) : null;

    private (string Symbol, Windows.UI.Color Color)? MoveAnnotation(int move)
    {
        if (_review is not GameReview r || EngineLocked || move >= ReviewedPlies || r.Label(move) is not MoveLabel label || !label.IsNotable()) return null;
        return (label.Symbol(), Hex(label));
    }

    private static Windows.UI.Color Hex(MoveLabel label) => NativeLichess.Board.BoardTheme.Hex((uint)label.Color());

    private void SetBar(double cloudShare) =>
        EvalBar.Set(ReviewEvalHere is PositionEval e ? e.Score.WhiteWin / 100 : cloudShare, WhiteAtBottom);

    /// <summary>Cloud arrows, unless the review is showing the better move.</summary>
    private void ApplyArrows() => Board.EngineArrows = Board.BestMoveArrow is null ? _cloudArrows : [];

    private void ShowTab()
    {
        int tab = Tabs.SelectedIndex;
        Moves.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExplorerPanel.Visibility = tab == ExplorerTab ? Visibility.Visible : Visibility.Collapsed;
        ReviewPanel.Visibility = tab == ReviewTab ? Visibility.Visible : Visibility.Collapsed;
        ImportPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateReviewPanel();
        UpdateExplorer();
    }

    private void OnStartReview(object sender, RoutedEventArgs e) => _ = StartReviewAsync();

    private void OnCancelReview(object sender, RoutedEventArgs e)
    {
        CancelReview();
        UpdateReview();
        UpdateEval();
    }

    private void CancelReview()
    {
        _reviewRun?.Cancel();
        _reviewRun = null;
    }

    private async Task StartReviewAsync()
    {
        if (Drilling) StopDrill();
        if (EngineLocked || _game.PlyCount == 0 || !EngineInstalled)
        {
            UpdateReviewPanel();
            return;
        }
        CancelReview();
        var review = new GameReview(_game);
        var run = new CancellationTokenSource();
        _review = review;
        _reviewRun = run;
        UpdateEval(); // pauses live analysis
        int movetime = ReviewMoveTimes[Math.Clamp(AppSettings.Current.ReviewDepth, 0, 2)];
        UpdateReview();
        try
        {
            int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
            await using var engine = await UciEngine.StartAsync(UciEngine.DefaultPath, threads, hashMb: 128, run.Token);
            await engine.NewGameAsync(run.Token);
            for (int ply = 0; ply <= review.Plies; ply++)
            {
                var position = review.Position(ply);
                var eval = PositionEval.ForFinished(position)
                    ?? PositionEval.FromResult(await engine.AnalyseAsync(position, movetime, multiPv: 2, run.Token));
                if (run.IsCancellationRequested) return;
                review.SetEval(ply, eval);
                UpdateReview();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            if (_reviewRun == run) Show("Game Review couldn't run Stockfish: " + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            if (_reviewRun == run)
            {
                _reviewRun = null;
                if (!review.IsComplete && review.Analysed == 0) _review = null; // cancelled before anything came in
                UpdateReview();
                UpdateEval(); // resumes live analysis
            }
            run.Dispose();
        }
    }

    /// <summary>Shows the review on the board, the move list, the verdict and the Review tab.</summary>
    private void UpdateReview()
    {
        Moves.Show(_game, _ply);

        // The board: a badge on the move just played and, if it wasn't the best, an arrow for the better move.
        Board.Badge = null;
        Board.BestMoveArrow = null;
        if (LabelHere is MoveLabel label && _review is GameReview r && !Drilling)
        {
            var move = _game.Moves[_ply - 1];
            Board.Badge = new NativeLichess.Board.SquareBadge(move.To, label.Symbol(), Hex(label));
            if (label is not (MoveLabel.Best or MoveLabel.Brilliant or MoveLabel.Great)
                && r.Eval(_ply - 1)?.BestMove is string best && _game.Positions[_ply - 1].ParseUci(best) is Move better)
                Board.BestMoveArrow = (better.From, better.To);

            Verdict.Visibility = Visibility.Visible;
            VerdictDot.Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(Hex(label));
            VerdictSymbol.Text = label.Symbol();
            VerdictTitle.Text = label.Title();
            VerdictText.Text = r.Explain(_ply - 1) ?? "";
        }
        else
        {
            Verdict.Visibility = Visibility.Collapsed;
        }
        ApplyArrows();
        if (ReviewEvalHere is PositionEval here) EvalBar.Set(here.Score.WhiteWin / 100, WhiteAtBottom);
        UpdateEvalVisibility();
        UpdateReviewPanel();
    }

    private void UpdateReviewPanel()
    {
        bool running = _reviewRun is not null;
        var review = EngineLocked ? null : _review;

        DrillPanel.Visibility = Drilling ? Visibility.Visible : Visibility.Collapsed;
        if (Drilling)
        {
            ReviewIntro.Visibility = ReviewProgressPanel.Visibility = ReviewResults.Visibility = Visibility.Collapsed;
            return;
        }

        ReviewIntro.Visibility = review is null && !running ? Visibility.Visible : Visibility.Collapsed;
        ReviewProgressPanel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        ReviewResults.Visibility = review is not null && review.Analysed > 1 ? Visibility.Visible : Visibility.Collapsed;
        ReviewAgainButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;

        // Before the review: what's needed to start it.
        int plies = _game.PlyCount;
        StartReviewButton.IsEnabled = !EngineLocked && plies > 0 && EngineInstalled;
        ReviewNote.Text = EngineLocked ? "Game Review is off while you're playing a game against a person."
            : !EngineInstalled ? "Stockfish isn't installed. See engine/README.md in the project to add it."
            : plies == 0 ? "Play or import some moves first."
            : $"Takes about {Math.Max(1, (int)Math.Round((plies + 1) * ReviewMoveTimes[Math.Clamp(AppSettings.Current.ReviewDepth, 0, 2)] / 1000.0))} seconds for this game ({(plies + 1) / 2} moves).";

        if (review is null) return;
        if (running)
        {
            ReviewProgress.Value = review.Progress;
            ReviewProgressText.Text = $"Reviewing… {review.Progress:0%}";
        }

        int matching = review.MatchingPlies(_game);
        bool changed = matching < review.Plies || _game.PlyCount != review.Plies;
        bool stopped = !running && !review.IsComplete;
        StaleText.Text = stopped ? $"The review was stopped at {review.Progress:0%}, so it only covers the start of the game."
            : "The moves changed since the review, so it only covers the moves before the change.";
        StaleText.Visibility = changed || stopped ? Visibility.Visible : Visibility.Collapsed;
        WhiteName.Text = _game.Headers.TryGetValue("White", out var w) && w != "?" ? w : "White";
        BlackName.Text = _game.Headers.TryGetValue("Black", out var b) && b != "?" ? b : "Black";
        WhiteAccuracy.Text = review.Accuracy(ChessColor.White) is double wa ? $"{wa:0.0}%" : "–";
        BlackAccuracy.Text = review.Accuracy(ChessColor.Black) is double ba ? $"{ba:0.0}%" : "–";

        var shares = new double?[review.Plies + 1];
        var marks = new List<(int, Windows.UI.Color)>();
        for (int ply = 0; ply <= review.Plies; ply++)
        {
            shares[ply] = review.Eval(ply)?.Score.WhiteWin / 100;
            if (ply > 0 && review.Label(ply - 1) is MoveLabel l && (l.IsError() || l is MoveLabel.Brilliant or MoveLabel.Great)) marks.Add((ply, Hex(l)));
        }
        Graph.Set(shares, marks, _ply);

        LabelTable.Children.Clear();
        var header = LabelRow(null, "", WhiteName.Text, BlackName.Text);
        header.Opacity = 0.6;
        LabelTable.Children.Add(header);
        foreach (var label in MoveLabels.All)
            LabelTable.Children.Add(LabelRow(label, label.Plural(), review.Count(label, ChessColor.White).ToString(), review.Count(label, ChessColor.Black).ToString()));
        UpdateLearnButtons(review);
    }

    private static Grid LabelRow(MoveLabel? label, string title, string white, string black)
    {
        var row = new Grid { ColumnSpacing = 8, Height = 24 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        if (label is MoveLabel l)
        {
            var dot = new Grid { Width = 20, Height = 20 };
            dot.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(Hex(l)) });
            dot.Children.Add(new TextBlock
            {
                Text = l.Symbol(),
                FontSize = 10,
                FontWeight = Microsoft.UI.Text.FontWeights.Black,
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(dot);
        }
        var name = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        if (label is MoveLabel colored && colored.IsError()) name.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Hex(colored));
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        foreach (var (text, column) in new[] { (white, 2), (black, 3) })
        {
            var cell = new TextBlock
            {
                Text = text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = label is null ? Microsoft.UI.Text.FontWeights.Normal : Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = text == "0" ? 0.35 : 1,
            };
            Grid.SetColumn(cell, column);
            row.Children.Add(cell);
        }
        return row;
    }

    private string StatusFor(Position position)
    {
        if (position.IsCheckmate) return $"Checkmate. {(position.SideToMove == ChessColor.White ? "Black" : "White")} wins.";
        if (position.IsStalemate) return "Stalemate.";
        if (position.IsInsufficientMaterial) return "Draw by insufficient material.";
        string side = position.SideToMove == ChessColor.White ? "White" : "Black";
        return position.IsCheck ? $"{side} to move, in check." : $"{side} to move.";
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
        switch (e.Key)
        {
            case VirtualKey.Left: GoTo(_ply - 1); break;
            case VirtualKey.Right: GoTo(_ply + 1); break;
            case VirtualKey.Home or VirtualKey.Up: GoTo(0); break;
            case VirtualKey.End or VirtualKey.Down: GoTo(_game.PlyCount); break;
            case VirtualKey.F: FlipBoard(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnNewBoard(object sender, RoutedEventArgs e)
    {
        CancelReview();
        _review = null;
        _game = new Game();
        _ply = 0;
        TitleText.Text = "Analysis board";
        Message.IsOpen = false;
        Refresh(animate: false);
    }

    private void OnFlip(object sender, RoutedEventArgs e) => FlipBoard();

    private void OnFirst(object sender, RoutedEventArgs e) => GoTo(0);

    private void OnPrevious(object sender, RoutedEventArgs e) => GoTo(_ply - 1);

    private void OnNext(object sender, RoutedEventArgs e) => GoTo(_ply + 1);

    private void OnLast(object sender, RoutedEventArgs e) => GoTo(_game.PlyCount);

    private void OnCopyFen(object sender, RoutedEventArgs e)
    {
        Copy(Current.ToFen());
        Show("FEN copied.", InfoBarSeverity.Success);
    }

    private void OnCopyPgn(object sender, RoutedEventArgs e)
    {
        Copy(_game.ToPgn());
        Show("PGN copied.", InfoBarSeverity.Success);
    }

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e)
    {
        string fen = Current.ToFen().Replace(' ', '_');
        string color = Board.Orientation == ChessColor.White ? "white" : "black";
        await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/analysis/standard/{fen}?color={color}"));
    }

    /// <summary>Asks for a FEN or PGN in a dialog and opens it on the board.</summary>
    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var box = new TextBox
        {
            PlaceholderText = "Paste a PGN game or a FEN position",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            IsSpellCheckEnabled = false,
            Width = 440,
            Height = 200,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Import a game or position",
            Content = box,
            PrimaryButtonText = "Import",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        if (await dialog.ShowOneAsync() == ContentDialogResult.Primary) Import(box.Text.Trim());
    }

    private void Import(string text)
    {
        if (text.Length == 0) return;
        try
        {
            Game game;
            if (NativeLichess.Lichess.Files.BoardImport.Fen(text) is Position position)
                game = new Game(position);
            else
                game = Pgn.Parse(text);

            CancelReview();
            _review = null;
            _game = game;
            _ply = game.PlyCount;
            Board.Orientation = ChessColor.White;
            Show(game.PlyCount > 0 ? $"Imported {game.PlyCount} moves." : "Position imported.", InfoBarSeverity.Success);
            Refresh(animate: false);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or InvalidOperationException)
        {
            Show(ex.Message, InfoBarSeverity.Error);
        }
    }

    private static void Copy(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private void Show(string text, InfoBarSeverity severity)
    {
        Message.Message = text;
        Message.Severity = severity;
        Message.IsOpen = true;
    }
}

/// <summary>A game to open on the Analysis board.</summary>
/// <param name="Review">Start Game Review straight away.</param>
public sealed record AnalysisRequest(Game Game, ChessColor Orientation, string? Title, bool AtEnd, bool Review = false);

/// <summary>A PGN file to open on the Analysis board.</summary>
public sealed record PgnFileRequest(string Path);

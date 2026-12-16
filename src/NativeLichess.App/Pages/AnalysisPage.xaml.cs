using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NativeLichess.Chess;
using NativeLichess.Lichess;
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
            PlayService.Current.PropertyChanged -= OnPlayChanged;
        };
        EvalToggle.IsOn = AppSettings.Current.CloudEval;
        UpdateEvalVisibility();
        Refresh(animate: false);
    }

    /// <summary>Opens a game sent from another section (a finished live game, for example).</summary>
    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not AnalysisRequest request) return;
        _game = request.Game;
        _ply = request.AtEnd ? _game.PlyCount : 0;
        Board.Orientation = request.Orientation;
        TitleText.Text = request.Title ?? "Analysis board";
        Message.IsOpen = false;
        Refresh(animate: false);
    }

    /// <summary>Engine help (cloud eval and arrows) is off while a game against a person is running.</summary>
    private static bool EngineLocked => PlayService.Current.EngineLocked;

    private void OnPlayChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlayService.EngineLocked)) return;
        UpdateEvalVisibility();
        UpdateEval();
    }

    private void UpdateEvalVisibility()
    {
        EvalToggle.IsEnabled = !EngineLocked;
        EvalBar.Visibility = AppSettings.Current.CloudEval && !EngineLocked ? Visibility.Visible : Visibility.Collapsed;
        LayoutBoard();
    }

    private Position Current => _game.Positions[_ply];

    private Move? LastMove => _ply > 0 ? _game.Moves[_ply - 1] : null;

    /// <summary>The board is square: as large as the space left of the side panel allows.</summary>
    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e) => LayoutBoard();

    private void LayoutBoard()
    {
        double barSpace = EvalBar.Visibility == Visibility.Visible ? EvalBar.Width + 10 : 0;
        double size = Math.Max(160, Math.Floor(Math.Min(BoardHost.ActualWidth - barSpace, BoardHost.ActualHeight)));
        Board.Width = size;
        Board.Height = size;
        EvalBar.Height = size;
    }

    private void FlipBoard()
    {
        Board.Flip();
        UpdateEval();
    }

    private void OnMovePlayed(object? sender, Move move)
    {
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
        StatusText.Text = StatusFor(position);
        Moves.Show(_game, _ply);
        UpdateEval();
    }

    // ------------------------------------------------------------------ cloud evaluation

    private const int MaxCachedEvals = 500;
    private readonly Dictionary<string, CloudEval?> _evalCache = [];
    private CancellationTokenSource? _evalFetch;

    private static LichessClient Client => AccountService.Current.Client;

    private bool WhiteAtBottom => Board.Orientation == ChessColor.White;

    /// <summary>Shows the cloud evaluation of the current position, from the cache or from Lichess.</summary>
    private void UpdateEval()
    {
        CancelEvalFetch();
        var position = Current;

        if (EngineLocked)
        {
            Board.EngineArrows = [];
            ShowEvalSummary("–", "Off while you're playing a game against a person.");
            PvList.Children.Clear();
            return;
        }

        if (!AppSettings.Current.CloudEval)
        {
            Board.EngineArrows = [];
            ShowEvalSummary("–", "Off");
            PvList.Children.Clear();
            return;
        }

        if (position.IsCheckmate || position.IsStalemate || position.IsInsufficientMaterial)
        {
            Board.EngineArrows = [];
            PvList.Children.Clear();
            bool mate = position.IsCheckmate;
            bool whiteWon = mate && position.SideToMove == ChessColor.Black;
            EvalBar.Set(mate ? (whiteWon ? 1 : 0) : 0.5, WhiteAtBottom);
            ShowEvalSummary(mate ? (whiteWon ? "1-0" : "0-1") : "½-½", "Game over");
            return;
        }

        string fen = position.ToFen();
        if (_evalCache.TryGetValue(fen, out var cached))
        {
            ShowEval(position, cached);
            return;
        }

        // Keep the bar where it is while loading, so stepping through moves doesn't make it jump.
        Board.EngineArrows = [];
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
            EvalBar.Set(0.5, WhiteAtBottom);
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
            Board.EngineArrows = [];
            EvalBar.Set(0.5, WhiteAtBottom);
            ShowEvalSummary("–", "No cloud analysis for this position.");
            return;
        }

        var best = eval.Pvs[0];
        EvalBar.Set(best.WhiteShare, WhiteAtBottom);
        string nodes = eval.Knodes is long k ? $" · {FormatNodes(k)} nodes" : "";
        ShowEvalSummary(best.Label, eval.Depth is int d ? $"Depth {d}{nodes}" : "Lichess cloud");

        var arrows = new List<(int From, int To)>();
        foreach (var pv in eval.Pvs)
        {
            var first = pv.UciMoves.Length > 0 ? position.ParseUci(pv.UciMoves[0]) : null;
            if (first is not Move move) continue;
            if (arrows.Count < 2) arrows.Add((move.From, move.To));
            PvList.Children.Add(PvRow(pv, position, move));
        }
        Board.EngineArrows = arrows;
    }

    private Button PvRow(CloudPv pv, Position position, Move first)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = pv.Label, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        var line = new TextBlock
        {
            Text = position.SanLine(pv.UciMoves, limit: 12),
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
        ToolTipService.SetToolTip(button, position.SanLine(pv.UciMoves) + "\n\nClick to play the first move.");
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
        UpdateEvalVisibility();
        UpdateEval();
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

    private void OnImport(object sender, RoutedEventArgs e)
    {
        string text = ImportBox.Text.Trim();
        if (text.Length == 0) return;
        try
        {
            Game game;
            if (!text.Contains('[') && !text.Contains('.') && Position.TryFromFen(text, out var position))
                game = new Game(position!);
            else
                game = Pgn.Parse(text);

            _game = game;
            _ply = game.PlyCount;
            Board.Orientation = ChessColor.White;
            ImportBox.Text = "";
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
public sealed record AnalysisRequest(Game Game, ChessColor Orientation, string? Title, bool AtEnd);

using NativeLichess.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// A game against Stockfish on this PC (no account, no network): the board, hints, takebacks,
/// resigning and premoves; at the end Review, Analyze, Rematch and New game.
/// </summary>
public sealed partial class OfflineGamePage : Page
{
    private OfflineGame _game = new(Position.Initial, ChessColor.White, 1);
    private Task<UciEngine>? _engine;
    private CancellationTokenSource? _think;
    private bool _thinking;
    private bool _hintPending;
    private (int From, int To)? _hint;
    private PremoveRequest? _premove;
    private bool _flipped;
    private int? _viewPly;
    private bool _endSoundPlayed;
    private bool _dialogOpen;           // only one ContentDialog may be open at a time

    public OfflineGamePage()
    {
        InitializeComponent();
        Board.MovePlayed += OnBoardMove;
        Board.PremoveChanged += (_, request) =>
        {
            _premove = request;
            Board.Premove = request;
            RenderStatus();
        };
        Board.AllowShapes = true;
        Moves.EmptyText = "Make your first move.";
        Moves.PlySelected += (_, ply) => GoTo(ply);
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
    }

    private Game Game => _game.Game;

    private int DisplayedPly => _viewPly ?? Game.PlyCount;

    private ChessColor Orientation => _flipped ? _game.PlayerColor.Opposite() : _game.PlayerColor;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (OfflinePlay.Current is not OfflineGame game)
        {
            App.MainWindow?.ShowLobby();
            return;
        }
        _game = game;
        _endSoundPlayed = game.IsOver;
        _engine = UciEngine.StartAsync(UciEngine.DefaultPath, threads: 1, hashMb: 32);
        GameInfo.Text = game.Practice is { } practice
            ? $"Endgame practice · {practice.Name} · {practice.GoalText}"
            : $"Offline · Level {game.Level}{(game.Game.StartPosition.IsChess960 ? " · Chess960" : "")}";
        ToolTipService.SetToolTip(GameInfo, game.Practice?.Tip);
        SetPlayers();
        Refresh(animate: false);
        Board.Focus(FocusState.Programmatic);
        if (_game.IsEnginesTurn) _ = EngineMoveAsync();
    }

    protected override async void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _think?.Cancel();
        var engine = _engine;
        _engine = null;
        if (engine is null) return;
        try
        {
            await (await engine).DisposeAsync();
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private async Task<UciEngine?> EngineAsync()
    {
        if (_engine is null) return null;
        try
        {
            return await _engine;
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            ShowError("Stockfish couldn't start: " + ex.Message);
            return null;
        }
    }

    // ------------------------------------------------------------------ moves

    private void OnBoardMove(object? sender, Move move)
    {
        if (_viewPly is not null || !_game.PlayerMove(move))
        {
            Refresh(animate: false);
            return;
        }
        _hint = null;
        AfterMove(animate: false);
        if (_game.IsEnginesTurn) _ = EngineMoveAsync();
    }

    private void AfterMove(bool animate)
    {
        OfflinePlay.Save();
        Refresh(animate);
        if (_game.IsOver && !_endSoundPlayed)
        {
            _endSoundPlayed = true;
            Sounds.GameEnd(); // after the last move's own sound, which this replaces
            if (_game.PracticeSucceeded == true) MarkEndgameDone(_game.PracticeId!);
        }
    }

    private async Task EngineMoveAsync()
    {
        _think?.Cancel();
        var cts = _think = new CancellationTokenSource();
        _thinking = true;
        RenderStatus();
        try
        {
            if (await EngineAsync() is not UciEngine engine) return;
            var searched = _game.Current;
            var level = _game.Strength;
            long started = Environment.TickCount64;
            string? uci = await engine.BestMoveAsync(searched, level.Skill, level.Depth, level.MovetimeMs, cts.Token);
            // A short pause so instant replies don't feel jarring.
            int wait = 350 - (int)(Environment.TickCount64 - started);
            if (wait > 0) await Task.Delay(wait, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (!_game.EngineMove(searched, uci)) return;
            _thinking = false;
            AfterMove(animate: _viewPly is null);
            PlayPremoveIfPossible();
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            if (_think == cts)
            {
                _thinking = false;
                RenderStatus();
                RenderActions();
            }
        }
    }

    private void PlayPremoveIfPossible()
    {
        if (_premove is not PremoveRequest pm || !_game.IsPlayersTurn) return;
        _premove = null;
        Board.Premove = null;
        if (_viewPly is null && _game.Current.ResolvePremove(pm.From, pm.To, pm.Promotion) is Move move && _game.PlayerMove(move))
        {
            AfterMove(animate: false);
            if (_game.IsEnginesTurn) _ = EngineMoveAsync();
        }
        else
        {
            RenderStatus();
        }
    }

    private async void ShowHint()
    {
        if (!_game.IsPlayersTurn || _thinking || _hintPending) return;
        _hintPending = true;
        RenderStatus();
        RenderActions();
        try
        {
            if (await EngineAsync() is not UciEngine engine) return;
            var searched = _game.Current;
            string? uci = await engine.BestMoveAsync(searched, 20, 16, 800);
            if (_game.Current.RepetitionKey != searched.RepetitionKey || uci is null) return;
            var move = searched.LegalMoves.FirstOrDefault(m => m.ToUci(searched.IsChess960) == uci);
            if (move == default) return;
            _hint = (move.From, move.To);
            _game.CountHint();
            OfflinePlay.Save();
        }
        catch (InvalidOperationException ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _hintPending = false;
            Refresh(animate: false);
        }
    }

    private void Takeback()
    {
        _think?.Cancel();
        _thinking = false;
        if (!_game.Takeback()) return;
        _hint = null;
        _premove = null;
        Board.Premove = null;
        _viewPly = null;
        OfflinePlay.Save();
        Refresh(animate: false);
        if (_game.IsEnginesTurn) _ = EngineMoveAsync();
    }

    private async void ConfirmResign()
    {
        if (_dialogOpen || _game.IsOver) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Resign this game?",
            Content = "Stockfish wins the game.",
            PrimaryButtonText = "Resign",
            CloseButtonText = "Keep playing",
            DefaultButton = ContentDialogButton.Close,
        };
        _dialogOpen = true;
        ContentDialogResult answer;
        try { answer = await dialog.ShowOneAsync(); }
        finally { _dialogOpen = false; }
        if (answer != ContentDialogResult.Primary || _game.IsOver) return;
        _think?.Cancel();
        _thinking = false;
        _game.Resign();
        _premove = null;
        Board.Premove = null;
        AfterMove(animate: false);
    }

    /// <summary>Remembers a practised endgame whose goal was met (shown ticked in Training).</summary>
    internal static void MarkEndgameDone(string id)
    {
        var done = AppSettings.Current.EndgamesDone.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (done.Add(id)) AppSettings.Current.EndgamesDone = string.Join(',', done);
    }

    private void Rematch()
    {
        OfflinePlay.Start(new OfflineGame(Game.StartPosition, _game.PlayerColor, _game.Level) { PracticeId = _game.PracticeId });
        App.MainWindow?.OpenOfflineGame();
    }

    // ------------------------------------------------------------------ rendering

    private void SetPlayers()
    {
        var you = new BoardPlayer(null, AccountService.Current.Account?.Username ?? "You", AccountService.Current.Account?.Title, null, null, null);
        var engine = new BoardPlayer(null, null, null, null, null, _game.Level);
        var top = Orientation.Opposite();
        TopBar.SetPlayer(top == _game.PlayerColor ? you : engine, top);
        BottomBar.SetPlayer(Orientation == _game.PlayerColor ? you : engine, Orientation);
        Board.Orientation = Orientation;
    }

    private void Refresh(bool animate)
    {
        var position = Game.Positions[DisplayedPly];
        Board.SetPosition(position, DisplayedPly > 0 ? Game.Moves[DisplayedPly - 1] : null, animate);
        TopBar.SetMaterial(position, Orientation.Opposite());
        BottomBar.SetMaterial(position, Orientation);
        bool live = _viewPly is null;
        Board.Movable = live && _game.IsPlayersTurn && !_thinking ? _game.PlayerColor : null;
        Board.PremoveColor = live && !_game.IsOver && AppSettings.Current.Premoves ? _game.PlayerColor : null;
        Board.BestMoveArrow = live ? _hint : null;

        Moves.Show(Game, DisplayedPly);
        ResultCard.Visibility = _game.IsOver ? Visibility.Visible : Visibility.Collapsed;
        ScoreText.Text = _game.Score;
        ResultText.Text = (_game.ResultText ?? "") + _game.PracticeSucceeded switch
        {
            true => $" Goal met: {_game.Practice!.GoalText.ToLowerInvariant()}. Well done!",
            false => $" Goal not met ({_game.Practice!.GoalText.ToLowerInvariant()}). Try again?",
            null => "",
        };
        StatsText.Text = _game.HintsUsed > 0 || _game.Takebacks > 0
            ? $"Hints used: {_game.HintsUsed} · Takebacks: {_game.Takebacks}"
            : "";
        RenderStatus();
        RenderActions();
        LayoutBoard();
    }

    private void RenderStatus()
    {
        Board.Movable = _viewPly is null && _game.IsPlayersTurn && !_thinking ? _game.PlayerColor : null;
        ThinkingRing.IsActive = _thinking || _hintPending;
        ThinkingRing.Visibility = ThinkingRing.IsActive ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text =
            _game.IsOver ? "" :
            _hintPending ? "Looking for the best move…" :
            _thinking && _premove is not null ? "Stockfish is thinking… Premove set." :
            _thinking ? "Stockfish is thinking…" :
            _hint is not null ? "Hint: the green arrow shows Stockfish's choice." :
            _viewPly is not null ? "Viewing an earlier move. Press End to go back to the game." :
            _game.IsPlayersTurn ? "Your turn." : "";
        StatusRow.Visibility = StatusText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderActions()
    {
        Actions.Children.Clear();
        Actions.ColumnDefinitions.Clear();
        var buttons = new List<Button>();
        if (_game.IsOver)
        {
            var review = ActionButton("\uE9D2", "Review", () =>
                App.MainWindow?.OpenAnalysis(new AnalysisRequest(Game, _game.PlayerColor, _game.Title, AtEnd: false, Review: true)));
            review.IsEnabled = Game.PlyCount > 0;
            ToolTipService.SetToolTip(review, "Game Review: check every move with Stockfish");
            buttons.Add(review);
            buttons.Add(ActionButton("\uE9D9", "Analyze", () =>
                App.MainWindow?.OpenAnalysis(new AnalysisRequest(Game, _game.PlayerColor, _game.Title, AtEnd: true))));
            bool practice = _game.Practice is not null;
            buttons.Add(ActionButton("\uE72C", practice ? "Try again" : "Rematch", Rematch));
            buttons.Add(ActionButton(practice ? "\uE7BE" : "\uE710", practice ? "Training" : "New", () =>
            {
                OfflinePlay.Close();
                if (practice) App.MainWindow?.OpenTraining(endgames: true);
                else App.MainWindow?.ShowLobby();
            }));
        }
        else
        {
            var hint = ActionButton("\uEA80", "Hint", ShowHint);
            hint.IsEnabled = _game.IsPlayersTurn && !_thinking && !_hintPending && _viewPly is null;
            ToolTipService.SetToolTip(hint, "Show the move Stockfish would play (H)");
            var takeback = ActionButton("\uE7A7", "Takeback", Takeback);
            takeback.IsEnabled = _game.CanTakeback;
            ToolTipService.SetToolTip(takeback, "Take back your last move (Ctrl+Z)");
            buttons.Add(hint);
            buttons.Add(takeback);
            buttons.Add(ActionButton("\uE7C1", "Resign", ConfirmResign));
        }
        // Four buttons don't fit on one row: two rows of two.
        int columns = buttons.Count == 4 ? 2 : buttons.Count;
        Actions.RowDefinitions.Clear();
        Actions.RowSpacing = 6;
        for (int c = 0; c < columns; c++) Actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < buttons.Count; i++)
        {
            if (i % columns == 0) Actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(buttons[i], i % columns);
            Grid.SetRow(buttons[i], i / columns);
            Actions.Children.Add(buttons[i]);
        }
    }

    private static Button ActionButton(string glyph, string text, Action onClick)
    {
        var content = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
        content.Children.Add(new TextBlock { Text = text });
        var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(6, 8, 6, 8) };
        button.Click += (_, _) => onClick();
        return button;
    }

    // ------------------------------------------------------------------ navigation and layout

    private void GoTo(int ply)
    {
        ply = Math.Clamp(ply, 0, Game.PlyCount);
        int? target = ply == Game.PlyCount ? null : ply;
        if (target == _viewPly) return;
        bool forwardOne = ply == DisplayedPly + 1;
        _viewPly = target;
        Refresh(animate: forwardOne);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        switch (e.Key)
        {
            case VirtualKey.Left: GoTo(DisplayedPly - 1); break;
            case VirtualKey.Right: GoTo(DisplayedPly + 1); break;
            case VirtualKey.Home or VirtualKey.Up: GoTo(0); break;
            case VirtualKey.End or VirtualKey.Down: GoTo(Game.PlyCount); break;
            case VirtualKey.F when !ctrl: Flip(); break;
            case VirtualKey.H when !ctrl: ShowHint(); break;
            case VirtualKey.Z when ctrl && _game.CanTakeback: Takeback(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Flip()
    {
        _flipped = !_flipped;
        SetPlayers();
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e) => LayoutBoard();

    private void LayoutBoard()
    {
        double bars = 2 * 44 + 2 * 6;
        double size = Math.Max(160, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight - bars)));
        Board.Width = size;
        Board.Height = size;
        TopBar.Width = size;
        BottomBar.Width = size;
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    private void OnLobby(object sender, RoutedEventArgs e)
    {
        if (_game.IsOver) OfflinePlay.Close();
        else OfflinePlay.Showing = false;
        App.MainWindow?.ShowLobby();
    }

    private void OnFlip(object sender, RoutedEventArgs e) => Flip();

    private void OnFirst(object sender, RoutedEventArgs e) => GoTo(0);

    private void OnPrevious(object sender, RoutedEventArgs e) => GoTo(DisplayedPly - 1);

    private void OnNext(object sender, RoutedEventArgs e) => GoTo(DisplayedPly + 1);

    private void OnLast(object sender, RoutedEventArgs e) => GoTo(Game.PlyCount);
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Services;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// "Learn from your mistakes", on the Review tab: after Game Review, go back to each position where one
/// side made a mistake or blunder and find a better move. The engine's lines are hidden meanwhile.
/// </summary>
public sealed partial class AnalysisPage
{
    private MistakeDrill? _drill;
    private UciEngine? _drillEngine;
    private CancellationTokenSource? _drillCheck;

    private bool Drilling => _drill is not null;

    private void OnLearnWhite(object sender, RoutedEventArgs e) => StartDrill(ChessColor.White);

    private void OnLearnBlack(object sender, RoutedEventArgs e) => StartDrill(ChessColor.Black);

    /// <summary>The Learn buttons under the review: how many mistakes each side has to learn from.</summary>
    private void UpdateLearnButtons(GameReview review)
    {
        bool usable = review.IsComplete && _reviewRun is null && review.MatchingPlies(_game) == review.Plies;
        LearnButtons.Visibility = usable ? Visibility.Visible : Visibility.Collapsed;
        if (!usable) return;
        foreach (var (button, color) in new[] { (LearnWhiteButton, ChessColor.White), (LearnBlackButton, ChessColor.Black) })
        {
            int count = MistakeDrill.MistakePlies(review, color).Count;
            string side = color == ChessColor.White ? WhiteName.Text : BlackName.Text;
            button.Content = count == 0 ? $"{side}: no mistakes" : $"{side} ({count})";
            button.IsEnabled = count > 0 && !EngineLocked;
            ToolTipService.SetToolTip(button, count == 0
                ? $"{side} made no mistakes or blunders in this game."
                : $"Find a better move in the {count} position{(count == 1 ? "" : "s")} where {side} went wrong.");
        }
    }

    private void StartDrill(ChessColor color)
    {
        if (_review is not GameReview review || EngineLocked) return;
        try
        {
            _drill = new MistakeDrill(review, color);
        }
        catch (ArgumentException ex)
        {
            Show(ex.Message, InfoBarSeverity.Informational);
            return;
        }
        Board.Orientation = color;
        Tabs.SelectedIndex = ReviewTab;
        ShowTab();
        ShowDrillPosition();
    }

    private void StopDrill()
    {
        _drillCheck?.Cancel();
        _drillCheck = null;
        _drill = null;
        if (_drillEngine is UciEngine engine)
        {
            _drillEngine = null;
            _ = engine.DisposeAsync().AsTask();
        }
        UpdateEvalVisibility();
        Refresh(animate: false);
    }

    private void OnStopDrill(object sender, RoutedEventArgs e) => StopDrill();

    private void OnDrillAnswer(object sender, RoutedEventArgs e)
    {
        if (_drill is not MistakeDrill drill) return;
        _drillCheck?.Cancel();
        drill.Reveal();
        RenderDrill(animate: true);
    }

    private void OnDrillNext(object sender, RoutedEventArgs e)
    {
        if (_drill is not MistakeDrill drill) return;
        _drillCheck?.Cancel();
        if (!drill.Next())
        {
            int solved = drill.Solved, total = drill.Plies.Count;
            StopDrill();
            Show($"Done: you found {solved} of {total}.", solved == total ? InfoBarSeverity.Success : InfoBarSeverity.Informational);
            return;
        }
        ShowDrillPosition();
    }

    /// <summary>Puts the board at the position before the current mistake.</summary>
    private void ShowDrillPosition()
    {
        if (_drill is not MistakeDrill drill) return;
        _ply = drill.Ply;
        Refresh(animate: false); // also hides the engine (see UpdateEval) and draws the drill
    }

    /// <summary>A move made on the board during the drill.</summary>
    private void TryDrillMove(Move move)
    {
        if (_drill is not MistakeDrill drill) return;
        if (!drill.Try(move))
        {
            if (drill.State == DrillState.Solved) Sounds.PlayMove(drill.Position, move);
            else Sounds.Error();
            RenderDrill(animate: true);
            return;
        }
        RenderDrill(animate: true);
        _ = CheckDrillMoveAsync(drill, move);
    }

    /// <summary>Asks Stockfish how good the tried move is (half a second on the position after it).</summary>
    private async Task CheckDrillMoveAsync(MistakeDrill drill, Move move)
    {
        _drillCheck?.Cancel();
        var check = new CancellationTokenSource();
        _drillCheck = check;
        try
        {
            _drillEngine ??= await UciEngine.StartAsync(UciEngine.DefaultPath, threads: 2, hashMb: 64, check.Token);
            var after = drill.Position.Play(move);
            var result = await _drillEngine.AnalyseAsync(after, movetimeMs: 500, multiPv: 1, check.Token);
            if (check.IsCancellationRequested || _drill != drill) return;
            if (result.Lines.Count > 0) drill.Check(move, result.Lines[0].Score);
            else drill.CheckFailed("Stockfish didn't answer. Try again.");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            if (_drill != drill) return;
            drill.CheckFailed("Stockfish couldn't check the move: " + ex.Message);
        }
        finally
        {
            if (_drillCheck == check) _drillCheck = null;
            check.Dispose();
        }
        if (_drill != drill) return;
        if (drill.State == DrillState.Solved) Sounds.PlayMove(drill.Position, move);
        else Sounds.Error();
        RenderDrill(animate: false);
    }

    /// <summary>Draws the drill: the board (with the tried move, if any) and the panel.</summary>
    private void RenderDrill(bool animate)
    {
        if (_drill is not MistakeDrill drill) return;
        var position = drill.Position;
        if (drill.ShownMove is Move shown)
            Board.SetPosition(position.Play(shown), shown, animate);
        else
            Board.SetPosition(position, drill.Ply > 0 ? _game.Moves[drill.Ply - 1] : null, animate);
        Board.Movable = drill.State is DrillState.Thinking or DrillState.Wrong ? drill.Color : null;
        Board.Badge = null;
        Board.BestMoveArrow = null;
        Board.EngineArrows = [];

        string side = drill.Color == ChessColor.White ? "White" : "Black";
        string label = drill.PlayedLabel switch
        {
            MoveLabel.Blunder => ", a blunder",
            MoveLabel.Mistake => ", a mistake",
            MoveLabel.Miss => ", a missed chance",
            _ => "",
        };
        DrillCount.Text = $"{drill.Index + 1} of {drill.Plies.Count}";
        DrillPrompt.Text = $"{side} played {MoveNumber(position)}{drill.Played} here{label}. Find a better move for {side}.";

        DrillStatus.Visibility = drill.Message is null ? Visibility.Collapsed : Visibility.Visible;
        DrillMessage.Text = drill.Message ?? "";
        bool checking = drill.State == DrillState.Checking;
        DrillBusy.IsActive = checking;
        DrillBusy.Visibility = checking ? Visibility.Visible : Visibility.Collapsed;
        DrillIcon.Visibility = checking ? Visibility.Collapsed : Visibility.Visible;
        bool solved = drill.State == DrillState.Solved;
        DrillIcon.Glyph = solved ? "\uE73E" : "\uE711"; // check mark / cross
        DrillIcon.Foreground = new SolidColorBrush(solved ? Windows.UI.Color.FromArgb(255, 0x5C, 0xA4, 0x3B) : Windows.UI.Color.FromArgb(255, 0xD6, 0x45, 0x3D));

        DrillAnswerButton.Visibility = solved ? Visibility.Collapsed : Visibility.Visible;
        DrillNextButton.Content = !solved ? "Skip" : drill.IsLast ? $"Finish ({drill.Solved} of {drill.Plies.Count} found)" : "Next mistake";
        DrillNextButton.Style = solved ? (Style)Application.Current.Resources["AccentButtonStyle"] : null;
    }

    /// <summary>"12. " for White's 12th move, "12... " for Black's.</summary>
    private static string MoveNumber(Position position) =>
        position.SideToMove == ChessColor.White ? $"{position.FullmoveNumber}. " : $"{position.FullmoveNumber}... ";
}

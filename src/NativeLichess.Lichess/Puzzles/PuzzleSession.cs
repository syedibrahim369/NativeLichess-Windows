using NativeLichess.Chess;
using NativeLichess.Lichess.Models;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Lichess.Puzzles;

public enum PuzzleFeedback
{
    YourTurn,
    Correct,
    Wrong,
    Solved,
    SolutionShown,
}

public enum PuzzleMoveResult
{
    Ignored,
    Wrong,
    Correct,
    Solved,
}

/// <summary>
/// Solving one Lichess puzzle, without any UI: the game up to the puzzle, the player's moves checked
/// against the solution (any checkmate also counts, as on lichess.org), the replies, hints and the
/// solution. The page adds the timing (replies after a short pause, the wrong move flashing).
/// </summary>
public sealed class PuzzleSession
{
    private PuzzleSession(PuzzleResponse data, Game line)
    {
        Data = data;
        Line = line;
        StartPly = line.PlyCount;
        PlayerColor = line.Current.SideToMove;
    }

    public PuzzleResponse Data { get; }

    public string Id => Data.Puzzle.Id;

    /// <summary>The source game up to the puzzle position, then the moves played while solving.</summary>
    public Game Line { get; }

    /// <summary>Ply of the puzzle position (the opponent's last move leads to it).</summary>
    public int StartPly { get; }

    public ChessColor PlayerColor { get; }

    public IReadOnlyList<string> Solution => Data.Puzzle.Solution;

    public int SolutionIndex { get; private set; }

    public PuzzleFeedback Feedback { get; private set; } = PuzzleFeedback.YourTurn;

    /// <summary>True once a wrong move, hint or the solution was used: the result counts as a loss.</summary>
    public bool Failed { get; private set; }

    /// <summary>The square of the piece to move, after <see cref="ShowHint"/>.</summary>
    public int? Hint { get; private set; }

    public bool IsFinished => Feedback is PuzzleFeedback.Solved or PuzzleFeedback.SolutionShown;

    public bool Won => Feedback == PuzzleFeedback.Solved && !Failed;

    public bool IsPlayersTurn =>
        !IsFinished && SolutionIndex < Solution.Count && Line.Current.SideToMove == PlayerColor;

    /// <summary>Builds the session from Lichess's answer. Throws <see cref="FormatException"/> if the moves don't parse.</summary>
    public static PuzzleSession Create(PuzzleResponse data)
    {
        var game = new Game();
        foreach (string san in data.Game.Pgn.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (san.EndsWith('.') || san is "1-0" or "0-1" or "1/2-1/2" or "*") continue; // tolerate numbered PGN
            if (!game.TryPlaySan(san)) throw new FormatException($"Puzzle {data.Puzzle.Id}: can't play \"{san}\".");
        }
        if (data.Puzzle.Solution.Count == 0) throw new FormatException($"Puzzle {data.Puzzle.Id} has no solution.");
        return new PuzzleSession(data, game);
    }

    private Move? Expected => SolutionIndex < Solution.Count ? Line.Current.ParseUci(Solution[SolutionIndex]) : null;

    /// <summary>Checks the player's move. A correct move is played; a wrong one is not (the board goes back).</summary>
    public PuzzleMoveResult TryMove(Move move)
    {
        if (!IsPlayersTurn || !Line.Current.IsLegal(move)) return PuzzleMoveResult.Ignored;
        bool mates = Line.Current.Play(move).IsCheckmate;
        if (move != Expected && !mates)
        {
            Failed = true;
            Feedback = PuzzleFeedback.Wrong;
            return PuzzleMoveResult.Wrong;
        }

        Hint = null;
        Line.Play(move);
        SolutionIndex++;
        if (mates || SolutionIndex >= Solution.Count)
        {
            Feedback = PuzzleFeedback.Solved;
            return PuzzleMoveResult.Solved;
        }
        Feedback = PuzzleFeedback.Correct;
        return PuzzleMoveResult.Correct;
    }

    /// <summary>Plays the opponent's reply after a correct move. Returns it, or null if none is due.</summary>
    public Move? PlayReply()
    {
        if (IsFinished || SolutionIndex >= Solution.Count || Line.Current.SideToMove == PlayerColor) return null;
        if (Expected is not Move reply) return null;
        Line.Play(reply);
        SolutionIndex++;
        if (SolutionIndex >= Solution.Count) Feedback = PuzzleFeedback.Solved;
        else Feedback = PuzzleFeedback.YourTurn;
        return reply;
    }

    /// <summary>Marks the square of the piece to move (and counts the puzzle as failed).</summary>
    public int? ShowHint()
    {
        if (!IsPlayersTurn || Expected is not Move m) return null;
        Failed = true;
        Hint = m.From;
        return Hint;
    }

    /// <summary>
    /// Plays the next move of the solution (call repeatedly, with a pause, to show it all).
    /// Returns null once the solution is complete.
    /// </summary>
    public Move? RevealNext()
    {
        Failed = true;
        Hint = null;
        if (Feedback != PuzzleFeedback.Solved) Feedback = PuzzleFeedback.SolutionShown;
        if (Expected is not Move m) return null;
        Line.Play(m);
        SolutionIndex++;
        return m;
    }
}

using NativeLichess.Chess;

namespace NativeLichess.Lichess.Engine;

/// <summary>Where a "Learn from your mistakes" drill stands on the current position.</summary>
public enum DrillState
{
    /// <summary>Waiting for a move.</summary>
    Thinking,

    /// <summary>A move was tried; Stockfish is checking it.</summary>
    Checking,

    /// <summary>The move tried wasn't good enough; try again.</summary>
    Wrong,

    /// <summary>Found (or shown): on to the next one.</summary>
    Solved,
}

/// <summary>
/// "Learn from your mistakes": the positions before one side's mistakes and blunders in a reviewed game,
/// one after another, to find a better move. The engine's best move counts, and so does any move that
/// keeps nearly as much (within <see cref="Tolerance"/> points of winning chances).
/// </summary>
public sealed class MistakeDrill
{
    /// <summary>How many points of winning chances (0–100) a move may give up and still count.</summary>
    public const double Tolerance = 4;

    private readonly GameReview _review;

    public MistakeDrill(GameReview review, Color color)
    {
        _review = review;
        Color = color;
        Plies = MistakePlies(review, color);
        if (Plies.Count == 0) throw new ArgumentException($"{(color == Color.White ? "White" : "Black")} made no mistakes to learn from.", nameof(color));
    }

    /// <summary>The side whose mistakes these are.</summary>
    public Color Color { get; }

    /// <summary>The plies (positions before the move) of the mistakes, in game order.</summary>
    public IReadOnlyList<int> Plies { get; }

    public int Index { get; private set; }

    public int Solved { get; private set; }

    public DrillState State { get; private set; } = DrillState.Thinking;

    /// <summary>What to tell the player about the last try ("Nf3 is the best move.").</summary>
    public string? Message { get; private set; }

    /// <summary>The move shown on the board: the one tried while it is checked or once solved.</summary>
    public Move? ShownMove { get; private set; }

    public int Ply => Plies[Index];

    public bool IsLast => Index == Plies.Count - 1;

    public Position Position => _review.Position(Ply);

    /// <summary>The move that was played here, in SAN.</summary>
    public string Played => Position.ToSan(_review.Move(Ply));

    /// <summary>What the played move was (Mistake, Miss or Blunder).</summary>
    public MoveLabel? PlayedLabel => _review.Label(Ply);

    /// <summary>The moves where <paramref name="color"/> made a mistake, miss or blunder and the review knows a better move.</summary>
    public static IReadOnlyList<int> MistakePlies(GameReview review, Color color)
    {
        var plies = new List<int>();
        for (int move = 0; move < review.Plies; move++)
        {
            if (review.Label(move) is not (MoveLabel.Mistake or MoveLabel.Miss or MoveLabel.Blunder)) continue;
            if (review.Position(move).SideToMove != color) continue;
            if (review.Eval(move)?.BestMove is not string best || review.Position(move).ParseUci(best) is null) continue;
            plies.Add(move);
        }
        return plies;
    }

    /// <summary>
    /// A move is tried. Returns true when it needs checking by the engine (then call <see cref="Check"/>
    /// with the evaluation of the position after it); false when it was settled straight away.
    /// </summary>
    public bool Try(Move move)
    {
        if (State is DrillState.Checking or DrillState.Solved) return false;
        var position = Position;
        string san = position.ToSan(move);
        if (_review.Eval(Ply)?.BestMove == move.ToUci(position.IsChess960))
        {
            Solve(move, $"{san} is the best move.");
            return false;
        }
        var after = position.Play(move);
        if (after.IsCheckmate)
        {
            Solve(move, $"{san} is checkmate!");
            return false;
        }
        State = DrillState.Checking;
        ShownMove = move;
        Message = "Checking with Stockfish…";
        // A finished position needs no engine: judge it now.
        if (PositionEval.ForFinished(after) is PositionEval finished)
        {
            Check(move, finished.Score);
            return false;
        }
        return true;
    }

    /// <summary>Judges a tried move by the engine's evaluation of the position after it.</summary>
    public void Check(Move move, EngineScore after)
    {
        if (State != DrillState.Checking || ShownMove != move) return;
        var position = Position;
        string san = position.ToSan(move);
        double best = _review.Eval(Ply)?.Score.WinFor(Color) ?? 50;
        double lost = best - after.WinFor(Color);
        if (lost < Tolerance)
        {
            Solve(move, $"{san} works too: it keeps the advantage.");
        }
        else
        {
            State = DrillState.Wrong;
            ShownMove = null;
            Message = $"{san} isn't it. Try again.";
        }
    }

    /// <summary>The engine couldn't check the move: let the player try again.</summary>
    public void CheckFailed(string why)
    {
        if (State != DrillState.Checking) return;
        State = DrillState.Wrong;
        ShownMove = null;
        Message = why;
    }

    /// <summary>Shows the engine's move (it doesn't count as solved).</summary>
    public void Reveal()
    {
        if (State == DrillState.Solved) return;
        var position = Position;
        if (_review.Eval(Ply)?.BestMove is not string uci || position.ParseUci(uci) is not Move best) return;
        State = DrillState.Solved;
        ShownMove = best;
        Message = $"The best move was {position.ToSan(best)}.";
    }

    /// <summary>On to the next mistake. Returns false when this was the last one.</summary>
    public bool Next()
    {
        if (IsLast) return false;
        Index++;
        State = DrillState.Thinking;
        ShownMove = null;
        Message = null;
        return true;
    }

    private void Solve(Move move, string message)
    {
        State = DrillState.Solved;
        ShownMove = move;
        Message = message;
        Solved++;
    }
}

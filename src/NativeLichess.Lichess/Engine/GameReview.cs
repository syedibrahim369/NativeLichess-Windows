using NativeLichess.Chess;

namespace NativeLichess.Lichess.Engine;

/// <summary>How good a move was, from best to worst.</summary>
public enum MoveLabel
{
    Brilliant,
    Great,
    Best,
    Excellent,
    Good,
    Inaccuracy,
    Mistake,
    Miss,
    Blunder,
}

public static class MoveLabels
{
    public static readonly IReadOnlyList<MoveLabel> All = Enum.GetValues<MoveLabel>();

    public static string Symbol(this MoveLabel label) => label switch
    {
        MoveLabel.Brilliant => "!!",
        MoveLabel.Great => "!",
        MoveLabel.Best => "★",
        MoveLabel.Excellent => "✓",
        MoveLabel.Good => "✓",
        MoveLabel.Inaccuracy => "?!",
        MoveLabel.Mistake => "?",
        MoveLabel.Miss => "✕",
        _ => "??",
    };

    public static string Title(this MoveLabel label) => label.ToString();

    /// <summary>"brilliant moves", "inaccuracies" …</summary>
    public static string Plural(this MoveLabel label) => label switch
    {
        MoveLabel.Brilliant => "Brilliant",
        MoveLabel.Great => "Great",
        MoveLabel.Inaccuracy => "Inaccuracies",
        MoveLabel.Mistake => "Mistakes",
        MoveLabel.Miss => "Misses",
        MoveLabel.Blunder => "Blunders",
        _ => label.ToString(),
    };

    /// <summary>Badge colour, 0xRRGGBB.</summary>
    public static int Color(this MoveLabel label) => label switch
    {
        MoveLabel.Brilliant => 0x1FB5A8,
        MoveLabel.Great => 0x5B8FC7,
        MoveLabel.Best => 0x6FAE3C,
        MoveLabel.Excellent => 0x88B04B,
        MoveLabel.Good => 0x8FA889,
        MoveLabel.Inaccuracy => 0xE3B521,
        MoveLabel.Mistake => 0xE5862B,
        MoveLabel.Miss => 0xE0645A,
        _ => 0xC9302C,
    };

    public static bool IsError(this MoveLabel label) => label >= MoveLabel.Inaccuracy;

    /// <summary>Labels worth a symbol in the move list: the special ones and the errors.</summary>
    public static bool IsNotable(this MoveLabel label) => label is MoveLabel.Brilliant or MoveLabel.Great || label.IsError();
}

/// <summary>What the engine found in one position: the best line's score and move, and the runner-up's score.</summary>
public sealed record PositionEval(EngineScore Score, string? BestMove, EngineScore? SecondScore, IReadOnlyList<string> Pv)
{
    /// <summary>Checkmate, stalemate and other finished positions need no engine.</summary>
    public static PositionEval? ForFinished(Position position)
    {
        if (position.IsCheckmate)
            return new(EngineScore.MateIn(position.SideToMove == Color.White ? -1 : 1), null, null, []); // the side to move is mated
        if (position.IsStalemate || position.IsInsufficientMaterial) return new(EngineScore.Centipawns(0), null, null, []);
        return null;
    }

    public static PositionEval FromResult(EngineResult result) => new(
        result.Lines.Count > 0 ? result.Lines[0].Score : EngineScore.Centipawns(0),
        result.BestMove ?? (result.Lines.Count > 0 && result.Lines[0].Pv.Count > 0 ? result.Lines[0].Pv[0] : null),
        result.Lines.Count > 1 ? result.Lines[1].Score : null,
        result.Lines.Count > 0 ? result.Lines[0].Pv : []);
}

/// <summary>
/// A move-by-move review of a game: engine evaluations of every position, a label for every move
/// (brilliant … blunder), accuracy per player and a sentence about each move. Evaluations come in one
/// position at a time (<see cref="SetEval"/>), so the review fills in while the engine works.
/// </summary>
public sealed class GameReview
{
    private readonly Game _game;
    private readonly PositionEval?[] _evals;
    private readonly MoveLabel?[] _labels;
    private readonly IReadOnlyList<string> _uci;

    public GameReview(Game game)
    {
        // A copy: the game on the board can change while the review runs.
        _game = new Game(game.StartPosition);
        foreach (var move in game.Moves) _game.Play(move);
        _evals = new PositionEval?[game.PlyCount + 1];
        _labels = new MoveLabel?[game.PlyCount];
        _uci = game.Moves.Select((m, i) => m.ToUci(game.Positions[i].IsChess960)).ToList();
    }

    /// <summary>The moves reviewed, in UCI: the review still applies while the game starts with these.</summary>
    public IReadOnlyList<string> UciMoves => _uci;

    public int Plies => _labels.Length;

    /// <summary>The position before move <paramref name="ply"/> (ply 0 is the start).</summary>
    public Position Position(int ply) => _game.Positions[ply];

    public Move Move(int index) => _game.Moves[index];

    public int Analysed { get; private set; }

    public bool IsComplete => Analysed >= _evals.Length;

    public double Progress => _evals.Length == 0 ? 1 : (double)Analysed / _evals.Length;

    public PositionEval? Eval(int ply) => ply >= 0 && ply < _evals.Length ? _evals[ply] : null;

    /// <summary>Label of the move with this index (the move from position i to i+1).</summary>
    public MoveLabel? Label(int move) => move >= 0 && move < _labels.Length ? _labels[move] : null;

    /// <summary>How many moves of the review still match this game (it may have been changed since).</summary>
    public int MatchingPlies(Game game)
    {
        int n = Math.Min(game.PlyCount, _uci.Count);
        for (int i = 0; i < n; i++)
            if (game.Moves[i].ToUci(game.Positions[i].IsChess960) != _uci[i]) return i;
        return n;
    }

    public void SetEval(int ply, PositionEval eval)
    {
        if (_evals[ply] is null) Analysed++;
        _evals[ply] = eval;
        // A new evaluation settles the move into this position, and can change the next one (a Miss
        // depends on the move before it).
        for (int move = Math.Max(0, ply - 1); move <= Math.Min(ply + 1, _labels.Length - 1); move++)
            _labels[move] = Classify(move);
    }

    // ------------------------------------------------------------------ labels

    /// <summary>Winning chances (0–100) the mover loses with this move, compared with the best move.</summary>
    public double? Loss(int move)
    {
        if (_evals[move] is not PositionEval before || _evals[move + 1] is not PositionEval after) return null;
        var mover = _game.Positions[move].SideToMove;
        return Math.Max(0, before.Score.WinFor(mover) - after.Score.WinFor(mover));
    }

    private MoveLabel? Classify(int move)
    {
        if (_evals[move] is not PositionEval before || _evals[move + 1] is not PositionEval after) return null;
        var position = _game.Positions[move];
        var played = _game.Moves[move];
        var mover = position.SideToMove;
        double winBefore = before.Score.WinFor(mover);
        double winAfter = after.Score.WinFor(mover);
        double loss = Math.Max(0, winBefore - winAfter);
        bool isBest = before.BestMove == _uci[move] || position.LegalMoves.Count == 1;

        if (loss <= 2 && position.LegalMoves.Count > 1)
        {
            // A sacrifice in a position that was already won only counts if it is the way to mate.
            bool mates = before.Score.Mate is int bm && (bm > 0) == (mover == Color.White)
                && (before.SecondScore is not EngineScore s || s.Mate is not int sm || (sm > 0) != (bm > 0) || Math.Abs(sm) > Math.Abs(bm));
            if (winAfter >= 50 && (winBefore < 97 || mates) && IsSacrifice(position, played, _game.Positions[move + 1]))
                return MoveLabel.Brilliant;
            if (before.SecondScore is EngineScore second && winBefore - second.WinFor(mover) >= 20 && winBefore < 97 && !IsRecapture(move) && !TakesTheGift(move))
                return MoveLabel.Great;
        }
        if (isBest) return MoveLabel.Best;
        if (loss < 2) return MoveLabel.Excellent;
        if (loss < 5) return MoveLabel.Good;
        // The opponent had just gone wrong and this move gave the chance back.
        if (loss >= 10 && move > 0 && Loss(move - 1) >= 10 && winBefore >= 55) return MoveLabel.Miss;
        if (loss >= 15) return MoveLabel.Blunder;
        if (loss >= 10) return MoveLabel.Mistake;
        return MoveLabel.Inaccuracy;
    }

    private static int Value(PieceType type) => type switch
    {
        PieceType.Pawn => 1,
        PieceType.Knight or PieceType.Bishop => 3,
        PieceType.Rook => 5,
        PieceType.Queen => 9,
        _ => 0,
    };

    /// <summary>
    /// True if the move puts a piece where the opponent can win material for it: it is attacked and
    /// undefended, or attacked by something cheaper, and it captured less than it is worth.
    /// </summary>
    public static bool IsSacrifice(Position before, Move move, Position after)
    {
        var piece = after[move.To];
        int value = Value(piece.Type);
        if (value < 3) return false; // pawns and the king
        int captured = before.IsCapture(move) ? Value(before.CapturedPiece(move).Type) : 0;

        var takers = after.LegalMoves.Where(m => m.To == move.To).Select(m => after[m.From].Type).ToList();
        if (takers.Count == 0) return false;
        bool defended = after.Attackers(move.To, piece.Color).Count > 0;
        int cheapest = takers.Min(t => t == PieceType.King ? 100 : Value(t));
        int lost = !defended ? value : cheapest < value ? value - cheapest : 0;
        return lost - captured >= 2;
    }

    /// <summary>Taking back on the square where the opponent just captured: natural, never "great".</summary>
    private bool IsRecapture(int move)
    {
        if (move == 0) return false;
        var previous = _game.Moves[move - 1];
        return _game.Positions[move - 1].IsCapture(previous) && _game.Moves[move].To == previous.To
            && _game.Positions[move].IsCapture(_game.Moves[move]);
    }

    /// <summary>Capturing what the opponent just left hanging: best, but not a "great" find.</summary>
    private bool TakesTheGift(int move) =>
        move > 0 && _game.Positions[move].IsCapture(_game.Moves[move]) && Loss(move - 1) >= 10;

    // ------------------------------------------------------------------ summary

    public int Count(MoveLabel label, Color color)
    {
        int n = 0;
        for (int i = 0; i < _labels.Length; i++)
            if (_labels[i] == label && _game.Positions[i].SideToMove == color) n++;
        return n;
    }

    /// <summary>Accuracy in percent, the way Lichess computes it from winning chances lost per move.</summary>
    public double? Accuracy(Color color)
    {
        var values = new List<double>();
        for (int i = 0; i < _labels.Length; i++)
        {
            if (_game.Positions[i].SideToMove != color || Loss(i) is not double loss) continue;
            values.Add(Math.Clamp(103.1668 * Math.Exp(-0.04354 * loss) - 3.1669, 0, 100));
        }
        if (values.Count == 0) return null;
        double mean = values.Average();
        double harmonic = values.Count / values.Sum(v => 1 / Math.Max(v, 1));
        return (mean + harmonic) / 2;
    }

    /// <summary>A sentence about a move: what it was and, if it wasn't the best, what was.</summary>
    public string? Explain(int move)
    {
        if (Label(move) is not MoveLabel label || _evals[move] is not PositionEval before || _evals[move + 1] is not PositionEval after) return null;
        var position = _game.Positions[move];
        var mover = position.SideToMove;
        string san = _game.SanMoves[move];
        string? bestSan = before.BestMove is string b && position.ParseUci(b) is Move best && b != _uci[move] ? position.ToSan(best) : null;
        string side = mover == Color.White ? "White" : "Black";
        string other = mover == Color.White ? "Black" : "White";

        string text = label switch
        {
            MoveLabel.Brilliant => $"{san} is brilliant: a sacrifice that works.",
            MoveLabel.Great => $"{san} is a great move: the only good one here.",
            MoveLabel.Best => position.LegalMoves.Count == 1 ? $"{san} was the only legal move." : $"{san} is the best move.",
            MoveLabel.Excellent => $"{san} is excellent.",
            MoveLabel.Good => $"{san} is a good move.",
            MoveLabel.Inaccuracy => $"{san} is an inaccuracy.",
            MoveLabel.Mistake => $"{san} is a mistake.",
            MoveLabel.Miss => $"{san} misses the chance {other} just gave.",
            _ => $"{san} is a blunder.",
        };

        if (label.IsError())
        {
            int? mateAgainst = after.Score.Mate is int m && (m > 0) != (mover == Color.White) ? Math.Abs(m) : null;
            bool hadMate = before.Score.Mate is int bm && (bm > 0) == (mover == Color.White);
            if (mateAgainst is int n) text += $" {other} now has mate in {n}.";
            else if (hadMate && after.Score.Mate is null) text += $" {side} had a forced mate.";
        }
        if (bestSan is not null && label is not (MoveLabel.Best or MoveLabel.Brilliant or MoveLabel.Great))
            text += $" {bestSan} was best.";
        return text;
    }
}

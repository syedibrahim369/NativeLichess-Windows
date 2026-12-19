namespace NativeLichess.Chess;

public enum GameStatus
{
    Ongoing,
    Checkmate,
    Stalemate,
    InsufficientMaterial,
    FiftyMoveRule,
    ThreefoldRepetition,
}

/// <summary>A line of moves from a start position, with SAN and every intermediate position kept.</summary>
public sealed class Game
{
    private readonly List<Position> _positions;
    private readonly List<Move> _moves = [];
    private readonly List<string> _san = [];

    public Game() : this(Position.Initial)
    {
    }

    public Game(Position start)
    {
        _positions = [start];
    }

    /// <summary>PGN tag pairs, in insertion order.</summary>
    public Dictionary<string, string> Headers { get; } = [];

    /// <summary>
    /// Comments from a PGN, keyed by the ply they follow (0: before the first move). Clock and eval
    /// commands such as [%clk 0:03:00] are left out.
    /// </summary>
    public Dictionary<int, string> Comments { get; } = [];

    public Position StartPosition => _positions[0];

    public Position Current => _positions[^1];

    /// <summary>Positions[i] is the position after i plies; Positions[0] is the start.</summary>
    public IReadOnlyList<Position> Positions => _positions;

    public IReadOnlyList<Move> Moves => _moves;

    public IReadOnlyList<string> SanMoves => _san;

    public int PlyCount => _moves.Count;

    public void Play(Move move)
    {
        var current = Current;
        string san = current.ToSan(move);
        var next = current.Play(move);
        _moves.Add(move);
        _san.Add(san);
        _positions.Add(next);
    }

    public bool TryPlayUci(string uci)
    {
        var move = Current.ParseUci(uci);
        if (move is null) return false;
        Play(move.Value);
        return true;
    }

    public bool TryPlaySan(string san)
    {
        var move = Current.ParseSan(san);
        if (move is null) return false;
        Play(move.Value);
        return true;
    }

    public void Undo()
    {
        if (_moves.Count == 0) return;
        _moves.RemoveAt(_moves.Count - 1);
        _san.RemoveAt(_san.Count - 1);
        _positions.RemoveAt(_positions.Count - 1);
        Comments.Remove(_moves.Count + 1);
    }

    /// <summary>Keeps only the first <paramref name="plies"/> moves.</summary>
    public void TruncateTo(int plies)
    {
        while (_moves.Count > Math.Max(0, plies)) Undo();
    }

    /// <summary>Builds a game from space-separated UCI moves, as the Lichess API sends them.</summary>
    public static Game FromUci(string? uciMoves, Position? start = null)
    {
        var game = new Game(start ?? Position.Initial);
        if (string.IsNullOrWhiteSpace(uciMoves)) return game;
        foreach (string uci in uciMoves.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!game.TryPlayUci(uci))
                throw new FormatException($"Illegal move '{uci}' after {game.PlyCount} plies.");
        return game;
    }

    public GameStatus Status
    {
        get
        {
            var p = Current;
            if (p.LegalMoves.Count == 0) return p.IsCheck ? GameStatus.Checkmate : GameStatus.Stalemate;
            if (p.IsInsufficientMaterial) return GameStatus.InsufficientMaterial;
            if (RepetitionCount() >= 3) return GameStatus.ThreefoldRepetition;
            if (p.HalfmoveClock >= 100) return GameStatus.FiftyMoveRule;
            return GameStatus.Ongoing;
        }
    }

    /// <summary>How many times the current position has occurred (including now).</summary>
    public int RepetitionCount()
    {
        string key = Current.RepetitionKey;
        int count = 0;
        // Only positions since the last irreversible move can repeat.
        for (int i = _positions.Count - 1; i >= 0; i--)
        {
            if (_positions[i].RepetitionKey == key) count++;
            if (_positions[i].HalfmoveClock == 0) break;
        }
        return count;
    }

    /// <summary>"1-0", "0-1", "1/2-1/2" when the rules end the game, otherwise "*".</summary>
    public string RulesResult => Status switch
    {
        GameStatus.Ongoing => "*",
        GameStatus.Checkmate => Current.SideToMove == Color.White ? "0-1" : "1-0",
        _ => "1/2-1/2",
    };

    public string ToPgn() => Pgn.Write(this);
}

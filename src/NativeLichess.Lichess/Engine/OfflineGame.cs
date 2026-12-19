using System.Text.Json;
using NativeLichess.Chess;

namespace NativeLichess.Lichess.Engine;

/// <summary>How strong Stockfish plays at one of the eight levels: Skill Level, depth and a time cap.</summary>
public sealed record OfflineLevel(int Skill, int Depth, int MovetimeMs);

/// <summary>
/// A game against Stockfish on this PC, with no account or network: the moves, whose side you play,
/// the level, hints and takebacks used, and resigning. The page asks the engine for its moves; this
/// class keeps the rules and saves an unfinished game so it can be resumed after the app quits.
/// </summary>
public sealed class OfflineGame
{
    /// <summary>Same presets as the Mac app.</summary>
    public static readonly OfflineLevel[] Levels =
    [
        new(0, 1, 50),
        new(3, 2, 100),
        new(6, 4, 150),
        new(9, 6, 250),
        new(12, 8, 400),
        new(15, 11, 600),
        new(18, 14, 900),
        new(20, 20, 1500),
    ];

    public OfflineGame(Position start, Color playerColor, int level)
    {
        Game = new Game(start);
        PlayerColor = playerColor;
        Level = Math.Clamp(level, 1, Levels.Length);
    }

    public Game Game { get; }

    public Color PlayerColor { get; }

    /// <summary>1–8.</summary>
    public int Level { get; }

    public OfflineLevel Strength => Levels[Level - 1];

    public int HintsUsed { get; private set; }

    public int Takebacks { get; private set; }

    public bool Resigned { get; private set; }

    /// <summary>The endgame being practised (an <see cref="Training.Endgames"/> id), or null for a normal game.</summary>
    public string? PracticeId { get; init; }

    public Training.EndgamePractice? Practice => Training.Endgames.Find(PracticeId);

    /// <summary>For endgame practice: whether the finished game met its goal (null while playing or for a normal game).</summary>
    public bool? PracticeSucceeded => Practice is { } p && IsOver ? !Resigned && p.Achieved(Game, PlayerColor) : null;

    public Position Current => Game.Current;

    public bool IsOver => Resigned || Game.Status != GameStatus.Ongoing;

    public bool IsPlayersTurn => !IsOver && Current.SideToMove == PlayerColor;

    public bool IsEnginesTurn => !IsOver && Current.SideToMove != PlayerColor;

    public string EngineName => $"Stockfish level {Level}";

    public string Title => Practice is { } p ? $"Endgame: {p.Name}"
        : PlayerColor == Color.White ? $"You vs {EngineName}" : $"{EngineName} vs You";

    /// <summary>"1-0", "0-1", "½-½" or "*".</summary>
    public string Score
    {
        get
        {
            if (Resigned) return PlayerColor == Color.White ? "0-1" : "1-0";
            return Game.RulesResult == "1/2-1/2" ? "½-½" : Game.RulesResult;
        }
    }

    /// <summary>Who won and how, or null while the game goes on.</summary>
    public string? ResultText
    {
        get
        {
            if (Resigned) return "You resigned. Stockfish wins.";
            return Game.Status switch
            {
                GameStatus.Ongoing => null,
                GameStatus.Checkmate => Current.SideToMove != PlayerColor ? "Checkmate. You win!" : "Checkmate. Stockfish wins.",
                GameStatus.Stalemate => "Stalemate. It's a draw.",
                GameStatus.InsufficientMaterial => "Draw: neither side can checkmate.",
                GameStatus.FiftyMoveRule => "Draw by the fifty-move rule.",
                GameStatus.ThreefoldRepetition => "Draw by threefold repetition.",
                _ => "Game over.",
            };
        }
    }

    /// <summary>Plays your move; false if it isn't your turn or the move isn't legal.</summary>
    public bool PlayerMove(Move move)
    {
        if (!IsPlayersTurn || !Current.IsLegal(move)) return false;
        Game.Play(move);
        return true;
    }

    /// <summary>
    /// Plays Stockfish's move, given in UCI, if the game is still at <paramref name="searched"/> (the
    /// position the engine looked at). False when the game moved on meanwhile or the move is illegal.
    /// </summary>
    public bool EngineMove(Position searched, string? uci)
    {
        if (!IsEnginesTurn || uci is null || Current.RepetitionKey != searched.RepetitionKey) return false;
        return Game.TryPlayUci(uci);
    }

    public void CountHint() => HintsUsed++;

    /// <summary>
    /// Takes back your last move: on your turn that's Stockfish's reply and your move, while Stockfish
    /// is thinking just your move. False when there's nothing of yours to take back.
    /// </summary>
    public bool Takeback()
    {
        if (Resigned || Game.PlyCount == 0) return false;
        int plies = Current.SideToMove == PlayerColor ? 2 : 1;
        int target = Math.Max(0, Game.PlyCount - plies);
        // When Stockfish has the first move, its opening move stays.
        if (PlayerColor != Game.StartPosition.SideToMove && target == 0) target = Math.Min(1, Game.PlyCount);
        if (target == Game.PlyCount) return false;
        Game.TruncateTo(target);
        Takebacks++;
        return true;
    }

    public bool CanTakeback
    {
        get
        {
            if (Resigned || Game.PlyCount == 0) return false;
            // Something of yours must be on the board.
            bool engineStarted = PlayerColor != Game.StartPosition.SideToMove;
            return Game.PlyCount > (engineStarted ? 1 : 0);
        }
    }

    public void Resign()
    {
        if (!IsOver) Resigned = true;
    }

    // ------------------------------------------------------------------ saving

    private sealed record Saved(string StartFen, bool Chess960, List<string> Moves, string PlayerColor, int Level, int HintsUsed, int Takebacks, string? PracticeId = null);

    /// <summary>The game as JSON, or null once it's over (nothing to resume).</summary>
    public string? Save()
    {
        if (IsOver) return null;
        var saved = new Saved(Game.StartPosition.ToFen(), Game.StartPosition.IsChess960,
            Game.Moves.Select(m => m.ToUci(Game.StartPosition.IsChess960)).ToList(),
            PlayerColor == Color.White ? "white" : "black", Level, HintsUsed, Takebacks, PracticeId);
        return JsonSerializer.Serialize(saved);
    }

    /// <summary>A game saved with <see cref="Save"/>; null if the text is empty or can't be read.</summary>
    public static OfflineGame? Restore(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(json);
            if (saved is null) return null;
            var game = new OfflineGame(Position.FromFen(saved.StartFen, saved.Chess960),
                saved.PlayerColor == "black" ? Color.Black : Color.White, saved.Level)
            {
                HintsUsed = saved.HintsUsed,
                Takebacks = saved.Takebacks,
                PracticeId = saved.PracticeId,
            };
            foreach (string uci in saved.Moves)
                if (!game.Game.TryPlayUci(uci)) break;
            return game.IsOver ? null : game;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or NotSupportedException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Chess960

    /// <summary>The Chess960 start position with Scharnagl number 0–959 (518 is the standard position).</summary>
    public static Position Chess960Start(int number)
    {
        number = ((number % 960) + 960) % 960;
        var rank = new char[8];
        int n = number;
        rank[(n % 4) * 2 + 1] = 'B'; n /= 4;                 // light-squared bishop: b, d, f, h
        rank[(n % 4) * 2] = 'B'; n /= 4;                     // dark-squared bishop: a, c, e, g
        PlaceInEmpty(rank, n % 6, 'Q'); n /= 6;
        var (k1, k2) = KnightPairs[n];
        // Place the second knight first so the first one's index still counts the same empty squares.
        PlaceInEmpty(rank, k2, 'N');
        PlaceInEmpty(rank, k1, 'N');
        PlaceInEmpty(rank, 0, 'R');
        PlaceInEmpty(rank, 0, 'K');
        PlaceInEmpty(rank, 0, 'R');
        string white = new(rank);
        string fen = $"{white.ToLowerInvariant()}/pppppppp/8/8/8/8/PPPPPPPP/{white} w KQkq - 0 1";
        return Position.FromFen(fen, chess960: true);
    }

    public static Position RandomChess960Start() => Chess960Start(Random.Shared.Next(960));

    private static readonly (int, int)[] KnightPairs =
        [(0, 1), (0, 2), (0, 3), (0, 4), (1, 2), (1, 3), (1, 4), (2, 3), (2, 4), (3, 4)];

    private static void PlaceInEmpty(char[] rank, int index, char piece)
    {
        for (int i = 0; i < 8; i++)
        {
            if (rank[i] != '\0') continue;
            if (index-- == 0)
            {
                rank[i] = piece;
                return;
            }
        }
    }
}

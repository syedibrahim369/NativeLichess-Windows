namespace NativeLichess.Lichess.Models;

/// <summary>/api/puzzle/daily and /api/puzzle/next: the puzzle and the game it comes from.</summary>
public sealed record PuzzleResponse(PuzzleGame Game, PuzzleInfo Puzzle);

/// <summary>The source game. <see cref="Pgn"/> is the SAN moves up to the puzzle position, separated by spaces.</summary>
public sealed record PuzzleGame(
    string Id,
    string Pgn,
    List<PuzzlePlayer>? Players,
    PuzzlePerfRef? Perf,
    string? Clock,
    bool? Rated);

public sealed record PuzzlePlayer(string? Name, string? Color, int? Rating, string? Title, string? UserId);

public sealed record PuzzlePerfRef(string? Key, string? Name);

/// <summary>The puzzle itself; <see cref="Solution"/> alternates the player's moves and the replies (UCI).</summary>
public sealed record PuzzleInfo(
    string Id,
    int Rating,
    int? Plays,
    List<string> Solution,
    List<string>? Themes,
    int? InitialPly);

public sealed record PuzzleBatch(List<PuzzleResponse>? Puzzles);

/// <summary>Results over a period (/api/puzzle/dashboard/{days}).</summary>
public sealed record PuzzlePerformance(int FirstWins, int Nb, int Performance, int PuzzleRatingAvg, int ReplayWins)
{
    public double WinRate => Nb > 0 ? (double)(FirstWins + ReplayWins) / Nb : 0;
}

public sealed record PuzzleThemeResults(PuzzlePerformance Results, string Theme);

public sealed record PuzzleDashboard(int Days, PuzzlePerformance Global, Dictionary<string, PuzzleThemeResults>? Themes);

/// <summary>Puzzle themes ("angles") and difficulties, as offered on lichess.org/training/themes.</summary>
public static class PuzzleThemes
{
    public static readonly IReadOnlyList<(string Id, string Name, string Group)> All =
    [
        ("mix", "Healthy mix", ""),
        ("opening", "Opening", "Phases"), ("middlegame", "Middlegame", "Phases"), ("endgame", "Endgame", "Phases"),
        ("rookEndgame", "Rook endgame", "Phases"), ("pawnEndgame", "Pawn endgame", "Phases"), ("queenEndgame", "Queen endgame", "Phases"),
        ("bishopEndgame", "Bishop endgame", "Phases"), ("knightEndgame", "Knight endgame", "Phases"), ("queenRookEndgame", "Queen and rook", "Phases"),
        ("fork", "Fork", "Motifs"), ("pin", "Pin", "Motifs"), ("skewer", "Skewer", "Motifs"), ("discoveredAttack", "Discovered attack", "Motifs"),
        ("doubleCheck", "Double check", "Motifs"), ("hangingPiece", "Hanging piece", "Motifs"), ("trappedPiece", "Trapped piece", "Motifs"),
        ("sacrifice", "Sacrifice", "Motifs"), ("deflection", "Deflection", "Motifs"), ("attraction", "Attraction", "Motifs"),
        ("clearance", "Clearance", "Motifs"), ("interference", "Interference", "Motifs"), ("intermezzo", "Intermezzo", "Motifs"),
        ("xRayAttack", "X-ray attack", "Motifs"), ("zugzwang", "Zugzwang", "Motifs"), ("quietMove", "Quiet move", "Motifs"),
        ("defensiveMove", "Defensive move", "Motifs"), ("capturingDefender", "Capture the defender", "Motifs"),
        ("exposedKing", "Exposed king", "Motifs"), ("kingsideAttack", "Kingside attack", "Motifs"), ("queensideAttack", "Queenside attack", "Motifs"),
        ("attackingF2F7", "Attacking f2 or f7", "Motifs"), ("advancedPawn", "Advanced pawn", "Motifs"), ("promotion", "Promotion", "Motifs"),
        ("underPromotion", "Underpromotion", "Motifs"), ("enPassant", "En passant", "Motifs"), ("castling", "Castling", "Motifs"),
        ("mate", "Checkmate", "Mates"), ("mateIn1", "Mate in 1", "Mates"), ("mateIn2", "Mate in 2", "Mates"), ("mateIn3", "Mate in 3", "Mates"),
        ("mateIn4", "Mate in 4", "Mates"), ("mateIn5", "Mate in 5 or more", "Mates"), ("backRankMate", "Back rank mate", "Mates"),
        ("smotheredMate", "Smothered mate", "Mates"), ("anastasiaMate", "Anastasia's mate", "Mates"), ("arabianMate", "Arabian mate", "Mates"),
        ("bodenMate", "Boden's mate", "Mates"), ("doubleBishopMate", "Double bishop mate", "Mates"), ("dovetailMate", "Dovetail mate", "Mates"),
        ("hookMate", "Hook mate", "Mates"),
        ("advantage", "Advantage", "Goals"), ("crushing", "Crushing", "Goals"), ("equality", "Equality", "Goals"),
        ("oneMove", "One-move puzzle", "Lengths"), ("short", "Short puzzle", "Lengths"), ("long", "Long puzzle", "Lengths"), ("veryLong", "Very long puzzle", "Lengths"),
        ("master", "Master games", "Origin"), ("masterVsMaster", "Master vs master", "Origin"), ("superGM", "Super GM games", "Origin"),
    ];

    public static readonly IReadOnlyList<string> Difficulties = ["easiest", "easier", "normal", "harder", "hardest"];

    /// <summary>"discoveredAttack" → "Discovered attack", "mateIn2" → "Mate in 2" (for themes not in the list).</summary>
    public static string Pretty(string id)
    {
        foreach (var t in All) if (t.Id == id) return t.Name;
        var sb = new System.Text.StringBuilder();
        foreach (char ch in id)
        {
            bool digitAfterLetter = char.IsDigit(ch) && sb.Length > 0 && !char.IsDigit(sb[^1]);
            if ((char.IsUpper(ch) || digitAfterLetter) && sb.Length > 0) sb.Append(' ');
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.Length == 0 ? id : char.ToUpperInvariant(sb[0]) + sb.ToString(1, sb.Length - 1);
    }
}

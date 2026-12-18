namespace NativeLichess.Lichess.Models;

/// <summary>Rating points for one time control: each point is [year, month (0-based), day, rating].</summary>
public sealed record RatingHistory(string Name, List<int[]>? Points)
{
    public IReadOnlyList<(DateTime Date, int Rating)> Entries =>
        (Points ?? []).Where(p => p.Length >= 4)
            .Select(p => (new DateTime(p[0], Math.Clamp(p[1] + 1, 1, 12), Math.Clamp(p[2], 1, DateTime.DaysInMonth(p[0], Math.Clamp(p[1] + 1, 1, 12)))), p[3]))
            .OrderBy(e => e.Item1)
            .ToList();
}

/// <summary>A game from /api/games/user (JSON export).</summary>
public sealed record GameExport(
    string Id,
    bool? Rated,
    string? Variant,
    string? Speed,
    string? Perf,
    long? CreatedAt,
    long? LastMoveAt,
    string? Status,
    GamePlayers Players,
    string? Winner,
    GameOpening? Opening,
    string? Moves,
    GameClock? Clock,
    string? InitialFen)
{
    /// <summary>"win", "loss", "draw" or "playing" for the player with this id.</summary>
    public string ResultFor(string userId)
    {
        if (Status is "started" or "created") return "playing";
        if (Winner is null) return "draw";
        bool white = string.Equals(Players.White.User?.Id, userId, StringComparison.OrdinalIgnoreCase);
        return (Winner == "white") == white ? "win" : "loss";
    }

    public bool IsBlack(string userId) => string.Equals(Players.Black.User?.Id, userId, StringComparison.OrdinalIgnoreCase);
}

public sealed record GamePlayers(GamePlayer White, GamePlayer Black);

public sealed record GamePlayer(LightUser? User, int? Rating, int? RatingDiff, int? AiLevel, bool? Provisional)
{
    public string DisplayName => User?.DisplayName ?? (AiLevel is int level ? $"Stockfish level {level}" : "Anonymous");
}

public sealed record GameOpening(string? Eco, string? Name);

public sealed record GameClock(int? Initial, int? Increment);

/// <summary>A player on a leaderboard (/api/player): their rating in that board's time control.</summary>
public sealed record LeaderboardUser(string Id, string Username, string? Title, Dictionary<string, LeaderboardPerf>? Perfs, bool? Online, bool? Patron)
{
    public int Rating(string perf) => Perfs is not null && Perfs.TryGetValue(perf, out var p) ? p.Rating ?? 0 : 0;
}

public sealed record LeaderboardPerf(int? Rating, int? Progress);

/// <summary>Names of Lichess's rating categories, in the order lichess.org shows them.</summary>
public static class PerfInfo
{
    public static readonly IReadOnlyList<string> Order =
    [
        "bullet", "blitz", "rapid", "classical", "correspondence", "ultraBullet", "chess960",
        "kingOfTheHill", "threeCheck", "antichess", "atomic", "horde", "racingKings", "crazyhouse",
        "puzzle", "storm", "racer", "streak",
    ];

    public static readonly IReadOnlyList<string> Leaderboards = ["bullet", "blitz", "rapid", "classical", "ultraBullet", "chess960"];

    public static string Name(string key) => key switch
    {
        "ultraBullet" => "UltraBullet",
        "chess960" => "Chess960",
        "kingOfTheHill" => "King of the Hill",
        "threeCheck" => "Three-check",
        "racingKings" => "Racing Kings",
        "storm" => "Puzzle Storm",
        "racer" => "Puzzle Racer",
        "streak" => "Puzzle Streak",
        "puzzle" => "Puzzles",
        _ => key.Length == 0 ? key : char.ToUpperInvariant(key[0]) + key[1..],
    };

    /// <summary>Puzzle Storm, Racer and Streak keep a best score instead of a rating.</summary>
    public static bool IsScore(string key) => key is "storm" or "racer" or "streak";
}

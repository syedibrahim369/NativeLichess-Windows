namespace NativeLichess.Lichess.Models;

/// <summary>Which games the opening explorer counts.</summary>
public enum ExplorerSource
{
    /// <summary>Over-the-board games between masters (rated 2200+). No sign-in needed.</summary>
    Masters,

    /// <summary>Rated Lichess games (blitz and slower, 1800+). Needs a signed-in token.</summary>
    Lichess,
}

/// <summary>The opening explorer's answer for one position.</summary>
public sealed record ExplorerResult(
    long White,
    long Draws,
    long Black,
    List<ExplorerMove>? Moves,
    List<ExplorerGame>? TopGames,
    ExplorerOpening? Opening)
{
    public long Total => White + Draws + Black;

    public IReadOnlyList<ExplorerMove> MoveList => Moves ?? [];

    public IReadOnlyList<ExplorerGame> GameList => TopGames ?? [];
}

/// <summary>One move played from the position, with how the games went after it.</summary>
public sealed record ExplorerMove(string Uci, string San, int? AverageRating, long White, long Draws, long Black)
{
    public long Total => White + Draws + Black;

    /// <summary>Percentages of White wins, draws and Black wins, rounded so they add up to 100.</summary>
    public (int White, int Draws, int Black) Percentages()
    {
        if (Total == 0) return (0, 0, 0);
        int white = (int)Math.Round(100.0 * White / Total);
        int black = (int)Math.Round(100.0 * Black / Total);
        return (white, Math.Max(0, 100 - white - black), black);
    }
}

public sealed record ExplorerOpening(string Eco, string Name);

public sealed record ExplorerPlayer(string? Name, int? Rating);

/// <summary>A notable game from the position.</summary>
public sealed record ExplorerGame(string Id, string? Winner, ExplorerPlayer White, ExplorerPlayer Black, int? Year, string? Month, string? Uci)
{
    /// <summary>"1-0", "0-1" or "½-½".</summary>
    public string Result => Winner switch { "white" => "1-0", "black" => "0-1", _ => "½-½" };
}

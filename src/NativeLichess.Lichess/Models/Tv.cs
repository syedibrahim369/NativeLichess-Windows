namespace NativeLichess.Lichess.Models;

/// <summary>One line of /api/tv/{channel}/feed: "featured" (a new game) or "fen" (a move).</summary>
public sealed record TvEvent(string T, TvPayload? D);

public sealed record TvPayload(
    string? Id,
    string? Orientation,
    List<TvPlayer>? Players,
    string? Fen,
    string? Lm,
    int? Wc,
    int? Bc);

public sealed record TvPlayer(string? Color, LightUser? User, int? Rating, int? Seconds, int? Ai)
{
    public BoardPlayer AsBoardPlayer() => new(User?.Id, User?.Name, User?.Title, Rating, null, Ai);
}

/// <summary>A Lichess TV channel: its id in the URL and its name.</summary>
public sealed record TvChannel(string Id, string Name)
{
    public static readonly IReadOnlyList<TvChannel> All =
    [
        new("best", "Top Rated"),
        new("bullet", "Bullet"),
        new("blitz", "Blitz"),
        new("rapid", "Rapid"),
        new("classical", "Classical"),
        new("ultraBullet", "UltraBullet"),
        new("chess960", "Chess960"),
        new("bot", "Bot"),
        new("computer", "Computer"),
    ];
}

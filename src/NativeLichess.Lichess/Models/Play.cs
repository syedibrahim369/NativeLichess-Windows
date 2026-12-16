namespace NativeLichess.Lichess.Models;

// Shapes from the Board API (https://lichess.org/api#tag/Board) and the account event stream.
// Everything Lichess may leave out is nullable.

public sealed record VariantInfo(string? Key, string? Name, string? Short);

public sealed record BoardPlayer(string? Id, string? Name, string? Title, int? Rating, bool? Provisional, int? AiLevel)
{
    public string DisplayName => AiLevel is int level ? $"Stockfish level {level}" : Name ?? Id ?? "Anonymous";
}

/// <summary>Clock settings in milliseconds.</summary>
public sealed record BoardClock(long? Initial, long? Increment);

public sealed record BoardState(
    string Moves,
    long? Wtime,
    long? Btime,
    long? Winc,
    long? Binc,
    string? Status,
    string? Winner,
    bool? Wdraw,
    bool? Bdraw,
    bool? Wtakeback,
    bool? Btakeback);

/// <summary>One line of a game stream: gameFull, gameState, chatLine or opponentGone, flattened.</summary>
public sealed record BoardEvent(
    string Type,
    // gameFull
    string? Id,
    bool? Rated,
    string? Speed,
    BoardPlayer? White,
    BoardPlayer? Black,
    string? InitialFen,
    VariantInfo? Variant,
    BoardClock? Clock,
    BoardState? State,
    // gameState
    string? Moves,
    long? Wtime,
    long? Btime,
    long? Winc,
    long? Binc,
    string? Status,
    string? Winner,
    bool? Wdraw,
    bool? Bdraw,
    bool? Wtakeback,
    bool? Btakeback,
    // chatLine
    string? Username,
    string? Text,
    string? Room,
    // opponentGone
    bool? Gone,
    int? ClaimWinInSeconds)
{
    public BoardState? AsState => Moves is null ? null
        : new BoardState(Moves, Wtime, Btime, Winc, Binc, Status, Winner, Wdraw, Bdraw, Wtakeback, Btakeback);
}

public sealed record ChallengePlayer(string Id, string? Name, int? Rating, string? Title, bool? Online, bool? Provisional)
{
    public string DisplayName => Name ?? Id;
}

public sealed record ChallengeTimeControl(string? Type, int? Limit, int? Increment, string? Show, int? DaysPerTurn)
{
    public string Label => Show ?? (DaysPerTurn is int d ? $"{d} day{(d == 1 ? "" : "s")}/move" : Type == "unlimited" ? "Unlimited" : "?");
}

public sealed record Challenge(
    string Id,
    string? Status,
    ChallengePlayer? Challenger,
    ChallengePlayer? DestUser,
    VariantInfo? Variant,
    bool? Rated,
    string? Speed,
    ChallengeTimeControl? TimeControl,
    string? Color,
    string? DeclineReason)
{
    /// <summary>"10+5 · Rated · Chess960".</summary>
    public string Summary => string.Join(" · ", new[]
    {
        TimeControl?.Label,
        Rated == true ? "Rated" : "Casual",
        Variant?.Key is "standard" or null ? null : Variant.Name,
    }.Where(s => s is not null));
}

public sealed record ChallengeList(List<Challenge>? In, List<Challenge>? Out);

public sealed record ChallengeEnvelope(Challenge? Challenge);

public sealed record EventOpponent(string? Id, string? Username, int? Rating, int? Ai);

public sealed record EventGame(string? GameId, string? Id, EventOpponent? Opponent, string? Source, string? Speed, string? Color)
{
    public string? AnyId => GameId ?? Id;
}

/// <summary>One line of /api/stream/event: gameStart, gameFinish, challenge, challengeCanceled, challengeDeclined.</summary>
public sealed record StreamEvent(string Type, EventGame? Game, Challenge? Challenge);

public sealed record NowPlaying(
    string GameId,
    string? Color,
    string? Fen,
    string? LastMove,
    EventOpponent? Opponent,
    bool? IsMyTurn,
    int? SecondsLeft,
    string? Speed,
    bool? Rated,
    VariantInfo? Variant)
{
    public string OpponentName => Opponent?.Ai is int ai ? $"Stockfish level {ai}" : Opponent?.Username ?? "Opponent";
}

public sealed record NowPlayingResponse(List<NowPlaying> NowPlaying);

public sealed record CreatedGame(string Id);

public sealed record AutocompleteResult(List<LightUser> Result);

/// <summary>Time control for a challenge: a clock (seconds + increment), days per move, or unlimited.</summary>
public sealed record ChallengeClock(int? LimitSeconds, int? IncrementSeconds, int? Days)
{
    public static ChallengeClock Unlimited { get; } = new(null, null, null);

    public static ChallengeClock Minutes(int minutes, int increment) => new(minutes * 60, increment, null);

    public static ChallengeClock Correspondence(int days) => new(null, null, days);

    /// <summary>"10+5", "3 days", "Unlimited".</summary>
    public string Label => LimitSeconds is int limit
        ? $"{(limit % 60 == 0 ? (limit / 60).ToString() : (limit / 60.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))}+{IncrementSeconds ?? 0}"
        : Days is int d ? $"{d} day{(d == 1 ? "" : "s")}" : "Unlimited";
}

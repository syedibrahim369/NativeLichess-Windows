using System.Text.Json.Serialization;

namespace NativeLichess.Lichess.Models;

// ------------------------------------------------------------------ friends

/// <summary>One entry of /api/users/status: whether a player is online, playing or streaming.</summary>
public sealed record UserStatus(string Id, string? Name, string? Title, bool? Online, bool? Playing, string? PlayingId, bool? Streaming, bool? Patron)
{
    public string DisplayName => string.IsNullOrEmpty(Title) ? Name ?? Id : $"{Title} {Name ?? Id}";
}

// ------------------------------------------------------------------ tournaments

public sealed record TournamentClock(int Limit, int Increment)
{
    /// <summary>"3+2", "½+0", "¼+0".</summary>
    public string Label => (Limit switch { 15 => "¼", 30 => "½", 45 => "¾", 90 => "1.5", _ => (Limit / 60).ToString() }) + "+" + Increment;
}

public sealed record TournamentVariant(string? Key, string? Name);

public sealed record TournamentPerf(string? Key, string? Name);

public sealed record TournamentPosition(string? Eco, string? Name, string? Fen);

public sealed record TournamentSchedule(string? Freq, string? Speed);

/// <summary>An arena as listed by /api/tournament.</summary>
public sealed record ArenaSummary(
    string Id,
    string? FullName,
    string? CreatedBy,
    int? Minutes,
    TournamentClock? Clock,
    bool? Rated,
    int? NbPlayers,
    TournamentVariant? Variant,
    long? StartsAt,
    long? FinishesAt,
    int? Status,
    TournamentPerf? Perf,
    TournamentPosition? Position,
    TournamentSchedule? Schedule,
    LightUser? Winner)
{
    public string Name => FullName ?? Id;

    public DateTimeOffset? Starts => StartsAt is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;

    public DateTimeOffset? Finishes => FinishesAt is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;

    public bool IsStandard => Variant?.Key is null or "standard";
}

public sealed record ArenaList(List<ArenaSummary>? Created, List<ArenaSummary>? Started, List<ArenaSummary>? Finished);

public sealed record ArenaSheet(string? Scores, bool? Fire);

public sealed record ArenaPlayer(string? Name, string? Title, int? Rank, int? Rating, int? Score, ArenaSheet? Sheet, bool? Withdraw);

public sealed record ArenaStanding(int? Page, List<ArenaPlayer>? Players);

public sealed record ArenaFeaturedPlayer(string? Name, string? Id, string? Title, int? Rank, int? Rating, bool? Berserk);

public sealed record ArenaFeatured(string? Id, string? Fen, string? LastMove, ArenaFeaturedPlayer? White, ArenaFeaturedPlayer? Black);

/// <summary>What the signed-in player's entry looks like: their rank, and whether they've withdrawn (paused).</summary>
public sealed record ArenaMe(int? Rank, bool? Withdraw, string? GameId);

public sealed record ArenaCondition(string? Condition, string? Verdict);

public sealed record ArenaVerdicts(List<ArenaCondition>? List, bool? Accepted);

/// <summary>/api/tournament/{id}: an arena with the first page of its standings.</summary>
public sealed record Arena(
    string Id,
    string? FullName,
    int? Minutes,
    TournamentClock? Clock,
    bool? Rated,
    bool? Berserkable,
    int? NbPlayers,
    string? Variant,
    bool? IsStarted,
    bool? IsFinished,
    int? SecondsToStart,
    int? SecondsToFinish,
    TournamentPerf? Perf,
    TournamentPosition? Position,
    ArenaStanding? Standing,
    ArenaFeatured? Featured,
    ArenaMe? Me,
    ArenaVerdicts? Verdicts,
    string? Description)
{
    public string Name => FullName ?? Id;

    /// <summary>The player is in the arena and not paused.</summary>
    public bool Joined => Me is { Withdraw: not true };
}

// ------------------------------------------------------------------ broadcasts

public sealed record BroadcastInfo(string? Format, string? Tc, string? FideTC, string? Location, string? TimeZone, string? Players, string? Website, string? Standings);

public sealed record BroadcastTour(string Id, string? Name, string? Slug, BroadcastInfo? Info, string? Description, string? Url, int? Tier, List<long>? Dates, string? Image)
{
    public string DisplayName => Name ?? Id;

    /// <summary>"12 – 20 Dec 2026" from the first and last dates.</summary>
    public string? DateRange
    {
        get
        {
            if (Dates is not { Count: > 0 }) return null;
            var from = DateTimeOffset.FromUnixTimeMilliseconds(Dates[0]).ToLocalTime();
            var to = DateTimeOffset.FromUnixTimeMilliseconds(Dates[^1]).ToLocalTime();
            if (from.Date == to.Date) return from.ToString("d MMM yyyy");
            return from.Year == to.Year
                ? (from.Month == to.Month ? $"{from:%d} – {to:d MMM yyyy}" : $"{from:d MMM} – {to:d MMM yyyy}")
                : $"{from:d MMM yyyy} – {to:d MMM yyyy}";
        }
    }
}

public sealed record BroadcastRound(string Id, string? Name, string? Slug, long? StartsAt, bool? Ongoing, bool? Finished, long? FinishedAt, string? Url)
{
    public string DisplayName => Name ?? Id;

    public DateTimeOffset? Starts => StartsAt is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
}

/// <summary>An event with its current (or next) round, as /api/broadcast/top lists them.</summary>
public sealed record BroadcastEntry(BroadcastTour Tour, BroadcastRound? Round, string? Group);

public sealed record BroadcastPage(int? CurrentPage, int? NextPage, List<BroadcastEntry>? CurrentPageResults);

public sealed record BroadcastTop(List<BroadcastEntry>? Active, List<BroadcastEntry>? Upcoming, BroadcastPage? Past);

/// <summary>/api/broadcast/{tourId}: the event and all its rounds.</summary>
public sealed record BroadcastWithRounds(BroadcastTour Tour, List<BroadcastRound>? Rounds);

public sealed record BroadcastPlayer(string? Name, string? Title, int? Rating, string? Fed, int? Clock)
{
    public string DisplayName => string.IsNullOrEmpty(Title) ? Name ?? "?" : $"{Title} {Name}";

    /// <summary>The clock in seconds (Lichess sends centiseconds).</summary>
    public double? ClockSeconds => Clock is int cs ? cs / 100.0 : null;
}

/// <summary>A game of a broadcast round: its id is the study chapter id.</summary>
public sealed record BroadcastGame(string Id, string? Name, string? Fen, List<BroadcastPlayer>? Players, string? LastMove, string? Status)
{
    public BroadcastPlayer? White => Players is { Count: > 0 } p ? p[0] : null;

    public BroadcastPlayer? Black => Players is { Count: > 1 } p ? p[1] : null;

    public bool Ongoing => Status is null or "*";
}

/// <summary>/api/broadcast/-/-/{roundId}: a round with its games.</summary>
public sealed record BroadcastRoundGames(BroadcastRound Round, BroadcastTour Tour, List<BroadcastGame>? Games);

// ------------------------------------------------------------------ studies

/// <summary>One entry of /api/study/by/{username}.</summary>
public sealed record StudySummary(string Id, string? Name, long? CreatedAt, long? UpdatedAt)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name!;

    public DateTimeOffset? Updated => UpdatedAt is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
}

/// <summary>A watched game's first stream line (players) or a move line (FEN, last move, clocks).</summary>
public sealed record GameStreamLine(
    string? Id,
    TournamentVariant? Variant,
    string? Fen,
    string? Lm,
    string? LastMove,
    int? Wc,
    int? Bc,
    GameStreamPlayers? Players,
    GameStreamStatus? Status,
    string? Winner);

public sealed record GameStreamPlayers(GameStreamPlayer? White, GameStreamPlayer? Black);

public sealed record GameStreamPlayer(LightUser? User, int? Rating, int? AiLevel, int? Seconds);

public sealed record GameStreamStatus(int? Id, string? Name);

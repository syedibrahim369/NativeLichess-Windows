using System.Globalization;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    // ------------------------------------------------------------------ games

    /// <summary>The signed-in user's games in progress.</summary>
    public async Task<List<NowPlaying>> NowPlayingAsync(CancellationToken ct = default) =>
        (await GetAsync<NowPlayingResponse>("/api/account/playing", [new("nb", "50")], ct).ConfigureAwait(false)).NowPlaying ?? [];

    /// <summary>Starts a game against Lichess's Stockfish (levels 1 to 8) and returns the game id.</summary>
    public async Task<string> ChallengeAiAsync(int level, string color, ChallengeClock clock, string variant = "standard", CancellationToken ct = default)
    {
        var form = new List<KeyValuePair<string, string>> { new("level", level.ToString(CultureInfo.InvariantCulture)), new("color", color), new("variant", variant) };
        AddClock(form, clock);
        return Decode<CreatedGame>(await PostAsync("/api/challenge/ai", form, ct).ConfigureAwait(false)).Id;
    }

    /// <summary>The live stream of one game: a gameFull line, then gameState, chatLine and opponentGone lines.</summary>
    public IAsyncEnumerable<string> GameStreamAsync(string gameId, CancellationToken ct = default) =>
        StreamAsync($"/api/board/game/stream/{Uri.EscapeDataString(gameId)}", ct: ct);

    public Task BoardMoveAsync(string gameId, string uci, CancellationToken ct = default) =>
        PostAsync($"/api/board/game/{Uri.EscapeDataString(gameId)}/move/{uci}", ct: ct);

    /// <summary>
    /// A game action: "resign", "abort", "draw/yes", "draw/no", "takeback/yes", "takeback/no",
    /// "claim-victory".
    /// </summary>
    public Task BoardActionAsync(string gameId, string action, CancellationToken ct = default) =>
        PostAsync($"/api/board/game/{Uri.EscapeDataString(gameId)}/{action}", ct: ct);

    public Task BoardChatAsync(string gameId, string text, CancellationToken ct = default) =>
        PostAsync($"/api/board/game/{Uri.EscapeDataString(gameId)}/chat", [new("room", "player"), new("text", text)], ct);

    /// <summary>
    /// Seeks an opponent in the lobby (rapid or classical only for third-party apps). Lichess keeps
    /// the seek while this stream stays open; the game itself arrives on the account event stream.
    /// </summary>
    public IAsyncEnumerable<string> SeekAsync(int minutes, int increment, bool rated, string variant = "standard", CancellationToken ct = default) =>
        StreamAsync("/api/board/seek", HttpMethod.Post,
        [
            new("rated", rated ? "true" : "false"),
            new("time", minutes.ToString(CultureInfo.InvariantCulture)),
            new("increment", increment.ToString(CultureInfo.InvariantCulture)),
            new("variant", variant),
            new("color", "random"),
        ], ct);

    /// <summary>The signed-in account's events: games starting and finishing, challenges.</summary>
    public IAsyncEnumerable<string> EventStreamAsync(CancellationToken ct = default) => StreamAsync("/api/stream/event", ct: ct);

    // ------------------------------------------------------------------ challenges

    public Task<ChallengeList> ChallengesAsync(CancellationToken ct = default) => GetAsync<ChallengeList>("/api/challenge", ct: ct);

    public async Task<Challenge> ChallengeAsync(string username, bool rated, string color, ChallengeClock clock, string variant = "standard", CancellationToken ct = default)
    {
        var form = new List<KeyValuePair<string, string>> { new("rated", rated ? "true" : "false"), new("color", color), new("variant", variant) };
        AddClock(form, clock);
        byte[] body = await PostAsync($"/api/challenge/{Uri.EscapeDataString(username)}", form, ct).ConfigureAwait(false);
        // Lichess answers with the challenge, wrapped in {"challenge": …} on some versions of the API.
        var envelope = Decode<ChallengeEnvelope>(body);
        return envelope.Challenge ?? Decode<Challenge>(body);
    }

    public Task AcceptChallengeAsync(string id, CancellationToken ct = default) =>
        PostAsync($"/api/challenge/{Uri.EscapeDataString(id)}/accept", ct: ct);

    public Task DeclineChallengeAsync(string id, string reason = "generic", CancellationToken ct = default) =>
        PostAsync($"/api/challenge/{Uri.EscapeDataString(id)}/decline", [new("reason", reason)], ct);

    public Task CancelChallengeAsync(string id, CancellationToken ct = default) =>
        PostAsync($"/api/challenge/{Uri.EscapeDataString(id)}/cancel", ct: ct);

    // ------------------------------------------------------------------ players

    /// <summary>Usernames starting with <paramref name="term"/> (at least 3 characters).</summary>
    public async Task<List<LightUser>> AutocompleteAsync(string term, CancellationToken ct = default) =>
        (await GetAsync<AutocompleteResult>("/api/player/autocomplete", [new("term", term), new("object", "true")], ct).ConfigureAwait(false)).Result ?? [];

    public Task<List<User>> OnlineBotsAsync(int count = 60, CancellationToken ct = default) =>
        NdJsonAsync<User>("/api/bot/online", [new("nb", count.ToString(CultureInfo.InvariantCulture))], ct);

    private static void AddClock(List<KeyValuePair<string, string>> form, ChallengeClock clock)
    {
        if (clock.LimitSeconds is int limit)
        {
            form.Add(new("clock.limit", limit.ToString(CultureInfo.InvariantCulture)));
            form.Add(new("clock.increment", (clock.IncrementSeconds ?? 0).ToString(CultureInfo.InvariantCulture)));
        }
        else if (clock.Days is int days)
        {
            form.Add(new("days", days.ToString(CultureInfo.InvariantCulture)));
        }
    }
}

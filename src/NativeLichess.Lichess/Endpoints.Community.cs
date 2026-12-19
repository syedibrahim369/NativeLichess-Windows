using System.Text;
using System.Globalization;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    // ------------------------------------------------------------------ friends

    /// <summary>The players you follow (needs a token with follow:read).</summary>
    public Task<List<User>> FollowingAsync(CancellationToken ct = default) =>
        NdJsonAsync<User>("/api/rel/following", ct: ct);

    /// <summary>Online, playing and streaming status of up to 100 players, with the ids of games being played.</summary>
    public async Task<List<UserStatus>> UserStatusAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        var all = new List<UserStatus>();
        foreach (var chunk in ids.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(100))
        {
            if (chunk.Length == 0) continue;
            all.AddRange(await GetAsync<List<UserStatus>>("/api/users/status",
                [new("ids", string.Join(',', chunk)), new("withGameIds", "true")], ct).ConfigureAwait(false));
        }
        return all;
    }

    public Task FollowAsync(string username, CancellationToken ct = default) =>
        PostAsync($"/api/rel/follow/{Uri.EscapeDataString(username)}", ct: ct);

    public Task UnfollowAsync(string username, CancellationToken ct = default) =>
        PostAsync($"/api/rel/unfollow/{Uri.EscapeDataString(username)}", ct: ct);

    /// <summary>Sends a private message (needs msg:write).</summary>
    public Task SendMessageAsync(string username, string text, CancellationToken ct = default) =>
        PostAsync($"/inbox/{Uri.EscapeDataString(username)}", [new("text", text)], ct);

    /// <summary>Watching any game as it's played: the first line has the players, then one line per move.</summary>
    public IAsyncEnumerable<string> WatchGameAsync(string gameId, CancellationToken ct = default) =>
        StreamAsync($"/api/stream/game/{Uri.EscapeDataString(gameId)}", ct: ct);

    // ------------------------------------------------------------------ tournaments

    /// <summary>Arenas that are about to start, running, or just finished.</summary>
    public Task<ArenaList> ArenasAsync(CancellationToken ct = default) =>
        GetAsync<ArenaList>("/api/tournament", ct: ct);

    /// <summary>One arena with the first page of its standings (and your entry when signed in).</summary>
    public Task<Arena> ArenaAsync(string id, CancellationToken ct = default) =>
        GetAsync<Arena>($"/api/tournament/{Uri.EscapeDataString(id)}", ct: ct);

    /// <summary>Joins an arena, or comes back after a pause (needs tournament:write).</summary>
    public Task JoinArenaAsync(string id, CancellationToken ct = default) =>
        PostAsync($"/api/tournament/{Uri.EscapeDataString(id)}/join", ct: ct);

    /// <summary>Leaves an arena before it starts, or pauses in a running one.</summary>
    public Task WithdrawArenaAsync(string id, CancellationToken ct = default) =>
        PostAsync($"/api/tournament/{Uri.EscapeDataString(id)}/withdraw", ct: ct);

    // ------------------------------------------------------------------ broadcasts

    /// <summary>Live and upcoming events, and a page of past ones.</summary>
    public Task<BroadcastTop> BroadcastsAsync(int page = 1, CancellationToken ct = default) =>
        GetAsync<BroadcastTop>("/api/broadcast/top", [new("page", page.ToString(CultureInfo.InvariantCulture))], ct);

    public Task<BroadcastWithRounds> BroadcastAsync(string tourId, CancellationToken ct = default) =>
        PublicAsync(auth => MakeRequest($"/api/broadcast/{Uri.EscapeDataString(tourId)}", authorized: auth), Decode<BroadcastWithRounds>, ct);

    public Task<BroadcastRoundGames> BroadcastRoundAsync(string roundId, CancellationToken ct = default) =>
        PublicAsync(auth => MakeRequest($"/api/broadcast/-/-/{Uri.EscapeDataString(roundId)}", authorized: auth), Decode<BroadcastRoundGames>, ct);

    /// <summary>The PGN of one broadcast game (a round is a study; a game is one of its chapters).</summary>
    public Task<string> BroadcastGamePgnAsync(string roundId, string gameId, CancellationToken ct = default) =>
        StudyChapterPgnAsync(roundId, gameId, ct);

    // ------------------------------------------------------------------ studies

    /// <summary>A player's studies, newest first (private ones too when it's you, with study:read).</summary>
    public Task<List<StudySummary>> StudiesByAsync(string username, CancellationToken ct = default) =>
        PublicAsync(auth => MakeRequest($"/api/study/by/{Uri.EscapeDataString(username)}", accept: "application/x-ndjson", authorized: auth),
            body => ParseNdJson<StudySummary>(Encoding.UTF8.GetString(body)), ct);

    /// <summary>Every chapter of a study as PGN, with comments but without side variations.</summary>
    public Task<string> StudyPgnAsync(string studyId, CancellationToken ct = default) =>
        PublicAsync(auth => MakeRequest($"/api/study/{Uri.EscapeDataString(studyId)}.pgn",
            query: [new("comments", "true"), new("variations", "false"), new("clocks", "true")], accept: "application/x-chess-pgn", authorized: auth), Encoding.UTF8.GetString, ct);

    public Task<string> StudyChapterPgnAsync(string studyId, string chapterId, CancellationToken ct = default) =>
        PublicAsync(auth => MakeRequest($"/api/study/{Uri.EscapeDataString(studyId)}/{Uri.EscapeDataString(chapterId)}.pgn",
            query: [new("comments", "true"), new("variations", "false"), new("clocks", "true")], accept: "application/x-chess-pgn", authorized: auth), Encoding.UTF8.GetString, ct);

    /// <summary>
    /// Reads something public with the token (so private content of the signed-in user shows), and again
    /// without it when Lichess refuses the token for a missing permission: public pages stay readable
    /// for a sign-in made before the app asked for that permission.
    /// </summary>
    private async Task<T> PublicAsync<T>(Func<bool, HttpRequestMessage> make, Func<byte[], T> read, CancellationToken ct)
    {
        if (Token is not { Length: > 0 }) return read(await SendAsync(make(false), ct).ConfigureAwait(false));
        try
        {
            return read(await SendAsync(make(true), ct).ConfigureAwait(false));
        }
        catch (LichessException ex) when (ex.IsMissingScope)
        {
            return read(await SendAsync(make(false), ct).ConfigureAwait(false));
        }
    }
}
using System.Globalization;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    /// <summary>Rating history for each time control the player has played.</summary>
    public Task<List<RatingHistory>> RatingHistoryAsync(string username, CancellationToken ct = default) =>
        GetAsync<List<RatingHistory>>($"/api/user/{Uri.EscapeDataString(username)}/rating-history", ct: ct);

    /// <summary>The player's most recent games, newest first, with moves (SAN) and opening names.</summary>
    public Task<List<GameExport>> UserGamesAsync(string username, int max = 20, CancellationToken ct = default) =>
        NdJsonAsync<GameExport>($"/api/games/user/{Uri.EscapeDataString(username)}",
        [
            new("max", max.ToString(CultureInfo.InvariantCulture)),
            new("moves", "true"),
            new("opening", "true"),
            new("clocks", "false"),
            new("evals", "false"),
        ], ct);

    /// <summary>The top 10 players of each time control, keyed by perf ("bullet", "blitz" …).</summary>
    public Task<Dictionary<string, List<LeaderboardUser>>> LeaderboardsAsync(CancellationToken ct = default) =>
        GetAsync<Dictionary<string, List<LeaderboardUser>>>("/api/player", ct: ct);
}

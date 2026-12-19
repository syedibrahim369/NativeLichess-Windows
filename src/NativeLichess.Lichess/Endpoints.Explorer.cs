using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    /// <summary>
    /// The moves played from a position (standard chess), from master games or rated Lichess games
    /// (blitz and slower, players rated 1800+; this one needs a signed-in token).
    /// </summary>
    public async Task<ExplorerResult> ExplorerAsync(ExplorerSource source, string fen, CancellationToken ct = default)
    {
        var query = new List<KeyValuePair<string, string>> { new("fen", fen), new("moves", "12") };
        string path;
        if (source == ExplorerSource.Masters)
        {
            path = "/masters";
            query.Add(new("topGames", "8"));
        }
        else
        {
            path = "/lichess";
            query.Add(new("variant", "standard"));
            query.Add(new("speeds", "blitz,rapid,classical"));
            query.Add(new("ratings", "1800,2000,2200,2500"));
            query.Add(new("topGames", "4"));
            query.Add(new("recentGames", "0"));
        }
        var request = MakeRequest(path, query: query, authorized: source == ExplorerSource.Lichess, baseUri: ExplorerUri);
        return Decode<ExplorerResult>(await SendAsync(request, ct).ConfigureAwait(false));
    }

    /// <summary>A game from the explorer's top games, as PGN (master games come from the explorer server).</summary>
    public Task<string> ExplorerGamePgnAsync(ExplorerSource source, string gameId, CancellationToken ct = default) =>
        source == ExplorerSource.Masters
            ? SendForStringAsync(MakeRequest($"/masters/pgn/{Uri.EscapeDataString(gameId)}", accept: "application/x-chess-pgn", authorized: false, baseUri: ExplorerUri), ct)
            : SendForStringAsync(MakeRequest($"/game/export/{Uri.EscapeDataString(gameId)}",
                query: [new("clocks", "false"), new("evals", "false")], accept: "application/x-chess-pgn"), ct);
}

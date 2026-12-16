using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    /// <summary>
    /// Lichess's cached cloud evaluation of a position, or null when it has none
    /// (only positions someone has analysed on lichess.org are in the cloud).
    /// </summary>
    public async Task<CloudEval?> CloudEvalAsync(string fen, int multiPv = 3, bool chess960 = false, CancellationToken ct = default)
    {
        var query = new List<KeyValuePair<string, string>> { new("fen", fen), new("multiPv", multiPv.ToString()) };
        if (chess960) query.Add(new("variant", "chess960"));
        try
        {
            return await GetAsync<CloudEval>("/api/cloud-eval", query, ct).ConfigureAwait(false);
        }
        catch (LichessException ex) when (ex.StatusCode == 404)
        {
            return null;
        }
    }
}

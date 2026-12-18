using System.Text.Json;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    /// <summary>The puzzle of the day (no token needed).</summary>
    public Task<PuzzleResponse> DailyPuzzleAsync(CancellationToken ct = default) =>
        GetAsync<PuzzleResponse>("/api/puzzle/daily", ct: ct);

    /// <summary>
    /// A new puzzle for the signed-in user (matched to their puzzle rating), or a random one when
    /// signed out. <paramref name="angle"/> is a theme id; "mix" and "normal" are the defaults.
    /// </summary>
    public Task<PuzzleResponse> NextPuzzleAsync(string angle = "mix", string difficulty = "normal", CancellationToken ct = default)
    {
        var query = new List<KeyValuePair<string, string>>();
        if (angle != "mix") query.Add(new("angle", angle));
        if (difficulty != "normal") query.Add(new("difficulty", difficulty));
        return GetAsync<PuzzleResponse>("/api/puzzle/next", query, ct);
    }

    /// <summary>
    /// Several puzzles at once for a theme. Unlike /api/puzzle/next (which repeats the same puzzle
    /// until a result is recorded), this lets the app skip a puzzle without counting it as a loss.
    /// </summary>
    public async Task<List<PuzzleResponse>> PuzzleBatchAsync(string angle = "mix", int count = 15, string difficulty = "normal", CancellationToken ct = default)
    {
        var query = new List<KeyValuePair<string, string>> { new("nb", count.ToString()) };
        if (difficulty != "normal") query.Add(new("difficulty", difficulty));
        var batch = await GetAsync<PuzzleBatch>($"/api/puzzle/batch/{Uri.EscapeDataString(angle)}", query, ct).ConfigureAwait(false);
        return batch.Puzzles ?? [];
    }

    /// <summary>Records a result on the signed-in account (needs puzzle:write).</summary>
    public Task SubmitPuzzleAsync(string id, bool win, CancellationToken ct = default)
    {
        string json = JsonSerializer.Serialize(new { solutions = new[] { new { id, win, rated = true } } });
        return SendAsync(MakeRequest("/api/puzzle/batch/mix", HttpMethod.Post, json: json), ct);
    }

    /// <summary>Results over the last <paramref name="days"/> days; null when there were none (Lichess answers 404).</summary>
    public async Task<PuzzleDashboard?> PuzzleDashboardAsync(int days, CancellationToken ct = default)
    {
        try
        {
            return await GetAsync<PuzzleDashboard>($"/api/puzzle/dashboard/{days}", ct: ct).ConfigureAwait(false);
        }
        catch (LichessException ex) when (ex.StatusCode == 404)
        {
            return null;
        }
    }
}

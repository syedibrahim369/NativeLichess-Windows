namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    /// <summary>
    /// The live feed of a TV channel ("best", "blitz", …): a "featured" line for each new game,
    /// then a "fen" line for every move. No token needed.
    /// </summary>
    public IAsyncEnumerable<string> TvFeedAsync(string channel, CancellationToken ct = default) =>
        StreamAsync($"/api/tv/{Uri.EscapeDataString(channel)}/feed", ct: ct);
}

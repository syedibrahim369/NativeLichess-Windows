using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using Xunit;

namespace NativeLichess.Chess.Tests;

/// <summary>Streaming searches and the analysis board's live analyser, run against the bundled Stockfish.</summary>
public class LiveAnalysisTests
{
    private static string EnginePath =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "engine", "stockfish.exe"));

    private static bool Legal(Position position, string uci) => position.ParseUci(uci) is not null;

    [Fact]
    public async Task StreamsLinesUntilStoppedAndThenStartsClean()
    {
        if (!File.Exists(EnginePath)) return;
        await using var engine = await UciEngine.StartAsync(EnginePath, threads: 1, hashMb: 16);

        // An endless search reports lines as it goes and stops when cancelled.
        var start = Position.Initial;
        var updates = new List<EngineResult>();
        using var stop = new CancellationTokenSource();
        var result = await engine.StreamAsync(start, depth: null, multiPv: 3, update =>
        {
            lock (updates) updates.Add(update);
            if (update.Lines.Count == 3 && update.Lines[0].Depth >= 8) stop.Cancel();
        }, stop.Token);
        Assert.NotEmpty(updates);
        Assert.Equal(3, result.Lines.Count);
        Assert.Equal([1, 2, 3], result.Lines.Select(l => l.Rank));
        Assert.True(Legal(start, result.BestMove!));
        Assert.All(updates, u => Assert.All(u.Lines, l => Assert.True(Legal(start, l.Pv[0]))));
        Assert.True(updates.Select(u => u.Lines[0].Depth).Max() >= 8);

        // The next search sees nothing of the previous one, and a Chess960 position works too.
        var chess960 = Position.FromFen("bqnb1rkr/pp3ppp/3ppn2/2p5/5P2/P2P4/NPP1P1PP/BQ1BNRKR w HFhf - 2 9");
        var seen = new List<EngineResult>();
        var deep = await engine.StreamAsync(chess960, depth: 10, multiPv: 2, update => seen.Add(update));
        Assert.True(chess960.IsChess960);
        Assert.Equal(2, deep.Lines.Count);
        Assert.Equal(10, deep.Lines[0].Depth);
        Assert.All(seen, u => Assert.All(u.Lines, l => Assert.True(Legal(chess960, l.Pv[0]), l.Pv[0])));
        Assert.True(Legal(chess960, deep.BestMove!));
    }

    [Fact]
    public async Task AnalyserFollowsTheLatestPosition()
    {
        if (!File.Exists(EnginePath)) return;
        await using var analyser = new LiveAnalyser(EnginePath, hashMb: 16);

        var first = Position.Initial;
        var second = Position.FromFen("r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 2 3");
        analyser.Analyse(first, new LiveAnalysisOptions(Lines: 2, Depth: null, Threads: 1));
        await Task.Delay(300);
        analyser.Analyse(second, new LiveAnalysisOptions(Lines: 2, Depth: 12, Threads: 2)); // also changes threads

        var done = await WaitFor(analyser, a => a.Finished);
        Assert.Equal(second.ToFen(), done.Fen);
        Assert.Equal(12, done.Depth);
        Assert.Equal(2, done.Result.Lines.Count);
        Assert.All(done.Result.Lines, l => Assert.True(Legal(second, l.Pv[0])));
        Assert.StartsWith("Stockfish", analyser.EngineName);
        Assert.Null(analyser.Error);

        // Stopping clears the result; the engine stays loaded and analyses the next position.
        analyser.Stop();
        Assert.Null(analyser.Latest);
        Assert.False(analyser.IsSearching);
        analyser.Analyse(first, new LiveAnalysisOptions(Lines: 1, Depth: 8, Threads: 2));
        var again = await WaitFor(analyser, a => a.Finished);
        Assert.Equal(first.ToFen(), again.Fen);
        Assert.Single(again.Result.Lines);
    }

    [Fact]
    public async Task AnalyserReportsAMissingEngine()
    {
        await using var analyser = new LiveAnalyser(Path.Combine(Path.GetTempPath(), "no-such-engine.exe"));
        analyser.Analyse(Position.Initial, new LiveAnalysisOptions());
        for (int i = 0; i < 50 && analyser.Error is null; i++) await Task.Delay(20);
        Assert.NotNull(analyser.Error);
        Assert.Null(analyser.Latest);
    }

    private static async Task<LiveAnalysis> WaitFor(LiveAnalyser analyser, Func<LiveAnalysis, bool> done)
    {
        for (int i = 0; i < 300; i++)
        {
            if (analyser.Latest is LiveAnalysis a && done(a)) return a;
            await Task.Delay(50);
        }
        throw new TimeoutException("The analysis didn't finish.");
    }
}

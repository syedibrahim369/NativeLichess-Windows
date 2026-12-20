using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Lichess.Training;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class TrainingTests
{
    [Fact]
    public void CoordinateRunCountsRightAndWrongAnswers()
    {
        var start = DateTimeOffset.UnixEpoch;
        var run = new CoordinateRun(CoordinateMode.FindSquare, TimeSpan.FromSeconds(30), start, new Random(7));
        Assert.NotEqual(run.Target, run.Upcoming);

        int next = run.Upcoming;
        Assert.True(run.Answer(run.Target, start.AddSeconds(1)));
        Assert.Equal(next, run.Target);
        Assert.False(run.Answer((run.Target + 1) % 64, start.AddSeconds(2)));
        Assert.True(run.Answer(Squares.Name(run.Target).ToUpperInvariant(), start.AddSeconds(3)));
        Assert.False(run.Answer("z9", start.AddSeconds(4)));
        Assert.Equal(2, run.Score);
        Assert.Equal(2, run.Mistakes);

        Assert.Equal(TimeSpan.FromSeconds(20), run.TimeLeft(start.AddSeconds(10)));
        Assert.True(run.IsOver(start.AddSeconds(31)));
        Assert.False(run.Answer(run.Target, start.AddSeconds(31))); // too late
        Assert.Equal(2, run.Score);
    }

    [Fact]
    public void EndgamePositionsAreLegalAndUnique()
    {
        Assert.Equal(Endgames.All.Count, Endgames.All.Select(e => e.Id).Distinct().Count());
        foreach (var e in Endgames.All)
        {
            var setup = PositionSetup.FromFen(e.Fen);
            Assert.True(setup.Problem() is null, $"{e.Id}: {setup.Problem()}");
            Assert.NotEmpty(e.Start.LegalMoves);
        }
    }

    [Fact]
    public void PracticeGameSavesItsEndgameAndScoresTheGoal()
    {
        var practice = Endgames.Find("kr-k")!;
        var game = new OfflineGame(practice.Start, practice.PlayerColor, 8) { PracticeId = practice.Id };
        Assert.Equal("Endgame: Rook against king", game.Title);
        var restored = OfflineGame.Restore(game.Save())!;
        Assert.Equal("kr-k", restored.PracticeId);
        Assert.Null(restored.PracticeSucceeded);

        // A finished draw counts for a draw goal but not for a win goal.
        var drawn = new Game(Position.FromFen("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1")); // stalemate
        Assert.False(practice.Achieved(drawn, Color.White));
        Assert.True(Endgames.Find("philidor")!.Achieved(drawn, Color.Black));
        var mated = new Game(Position.FromFen("R5k1/5ppp/8/8/8/8/8/6K1 b - - 0 1"));
        Assert.True(practice.Achieved(mated, Color.White));
    }

    /// <summary>Stockfish agrees with every goal: a clear win where you must win, close to equal where you must draw.</summary>
    [Fact]
    public async Task StockfishAgreesWithTheGoals()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "engine", "stockfish.exe"));
        if (!File.Exists(path)) return;
        await using var engine = await UciEngine.StartAsync(path, threads: 1, hashMb: 64);
        foreach (var e in Endgames.All)
        {
            var result = await engine.AnalyseToDepthAsync(e.Start, depth: 24);
            var score = result.Lines[0].Score;
            double win = score.WinFor(e.PlayerColor);
            Console.WriteLine($"EVAL {e.Id}: {score.Label} ({win:0}%)");
            // Without tablebases Stockfish shows bishop and knight as only about +2, though it is a forced mate,
            // A fixed depth keeps the answer the same when other tests share the CPU.
            if (e.Goal == EndgameGoal.Win) Assert.True(win > (e.Id == "kbn-k" ? 55 : 85), $"{e.Id}: {score.Label} isn't a clear win");
            else Assert.True(win is > 30 and < 70, $"{e.Id}: {score.Label} isn't a draw");
        }
    }
}

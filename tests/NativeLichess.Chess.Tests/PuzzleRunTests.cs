using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.Puzzles;

namespace NativeLichess.Chess.Tests;

public class PuzzleRunTests
{
    // One-move puzzle: Scholar's mate. Two-move puzzle: Bc4, reply Nf6, then Ng5.
    private static PuzzleResponse Mate(string id, int rating) =>
        new(new PuzzleGame("g" + id, "e4 e5 Bc4 Nc6 Qh5 Nf6", null, null, null, true),
            new PuzzleInfo(id, rating, 10, ["h5f7"], null, null));

    private static PuzzleResponse Long(string id, int rating) =>
        new(new PuzzleGame("g" + id, "e4 e5 Nf3 Nc6", null, null, null, true),
            new PuzzleInfo(id, rating, 10, ["f1c4", "g8f6", "f3g5"], null, null));

    private static Move Uci(PuzzleRun run, string uci) => run.Current!.Line.Current.ParseUci(uci)!.Value;

    [Fact]
    public void TimedRunStartsEasiestFirstAndCountsSolves()
    {
        long now = 0;
        var run = new PuzzleRun(RunMode.Timed, 180, () => now);
        run.Add([Mate("b", 1500), Mate("a", 900), Mate("a", 900)]);
        Assert.Equal(2, run.Queued); // the duplicate is dropped
        run.Start();
        Assert.Equal("a", run.Current!.Id);

        Assert.Equal(RunMoveResult.Solved, run.Move(Uci(run, "h5f7")));
        Assert.Equal(1, run.Score);
        run.NextPuzzle();
        Assert.Equal("b", run.Current!.Id);

        now = 60_000;
        Assert.Equal(120, run.SecondsLeft);
        Assert.False(run.CheckTime());
        now = 180_000;
        Assert.True(run.CheckTime());
        Assert.Equal(RunPhase.Finished, run.Phase);
        Assert.Equal(RunMoveResult.Ignored, run.Move(default));
    }

    [Fact]
    public void RepliesCompleteLongerPuzzles()
    {
        var run = new PuzzleRun(RunMode.Timed);
        run.Add([Long("x", 1200)]);
        run.Start();
        Assert.Equal(RunMoveResult.Correct, run.Move(Uci(run, "f1c4")));
        Assert.Equal("g8f6", run.PlayReply()!.Value.ToUci());
        Assert.Equal(RunMoveResult.Solved, run.Move(Uci(run, "f3g5")));
        Assert.Equal(1, run.Score);
        Assert.Equal(1200, run.HighestSolved);
    }

    [Fact]
    public void ThreeStrikesEndATimedRun()
    {
        var run = new PuzzleRun(RunMode.Timed);
        run.Add([Long("1", 1000), Long("2", 1001), Long("3", 1002), Long("4", 1003)]);
        run.Start();
        Assert.Equal(RunMoveResult.Wrong, run.Move(Uci(run, "d2d4")));
        run.NextPuzzle();
        Assert.Equal(RunMoveResult.Wrong, run.Move(Uci(run, "d2d4")));
        run.NextPuzzle();
        Assert.Equal(RunMoveResult.RunOver, run.Move(Uci(run, "d2d4")));
        Assert.Equal(3, run.Strikes);
        Assert.Equal(RunPhase.Finished, run.Phase);
        Assert.Equal(3, run.Results.Count);
        Assert.All(run.Results, r => Assert.False(r.Solved));
    }

    [Fact]
    public void StreakEndsOnFirstMistakeAndAllowsOneSkip()
    {
        var run = new PuzzleRun(RunMode.Streak);
        Assert.Equal("easiest", run.Difficulty);
        run.Add([Mate("1", 800), Mate("2", 850), Mate("3", 900)]);
        run.Start();

        Assert.True(run.Skip());
        Assert.Equal("2", run.Current!.Id);
        Assert.False(run.Skip());

        Assert.Equal(RunMoveResult.Solved, run.Move(Uci(run, "h5f7")));
        run.NextPuzzle();
        Assert.Equal(RunMoveResult.RunOver, run.Move(Uci(run, "d2d4")));
        Assert.Equal(1, run.Score);
        Assert.Equal(0, run.SecondsLeft);

        run.NextTier();
        run.NextTier();
        Assert.Equal("normal", run.Difficulty);
    }

    [Fact]
    public void EmptyQueueWaitsForMore()
    {
        var run = new PuzzleRun(RunMode.Streak);
        run.Start();
        Assert.Null(run.Current);
        Assert.True(run.NeedsMore);
        run.Add([Mate("1", 800)]);
        run.NextPuzzle();
        Assert.NotNull(run.Current);
    }
}

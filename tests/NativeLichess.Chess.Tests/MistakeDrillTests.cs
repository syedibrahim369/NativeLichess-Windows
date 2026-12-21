using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class MistakeDrillTests
{
    /// <summary>1. e4 e5 2. Qh5 Nc6 3. Bc4 Nf6?? 4. Qxf7#, reviewed: Black's 3...Nf6 is a blunder (3...g6 holds).</summary>
    private static GameReview ScholarsMate()
    {
        var game = new Game();
        foreach (string san in new[] { "e4", "e5", "Qh5", "Nc6", "Bc4", "Nf6", "Qxf7#" })
            game.Play(game.Positions[^1].ParseSan(san)!.Value);
        var review = new GameReview(game);
        string[] best = ["e2e4", "e7e5", "d1h5", "b8c6", "f1c4", "g7g6", "h5f7"];
        for (int ply = 0; ply < 5; ply++) review.SetEval(ply, new PositionEval(EngineScore.Centipawns(30), best[ply], null, []));
        review.SetEval(5, new PositionEval(EngineScore.Centipawns(50), best[5], null, []));
        review.SetEval(6, new PositionEval(EngineScore.MateIn(1), best[6], null, []));
        review.SetEval(7, PositionEval.ForFinished(game.Positions[7])!);
        return review;
    }

    private static Move Uci(MistakeDrill drill, string uci) => drill.Position.ParseUci(uci)!.Value;

    [Fact]
    public void FindsEachSidesMistakes()
    {
        var review = ScholarsMate();
        Assert.Equal(MoveLabel.Blunder, review.Label(5));
        Assert.Equal([5], MistakeDrill.MistakePlies(review, Color.Black));
        Assert.Empty(MistakeDrill.MistakePlies(review, Color.White));
        Assert.Throws<ArgumentException>(() => new MistakeDrill(review, Color.White));

        var drill = new MistakeDrill(review, Color.Black);
        Assert.Equal(5, drill.Ply);
        Assert.Equal("Nf6", drill.Played);
        Assert.Equal(MoveLabel.Blunder, drill.PlayedLabel);
        Assert.True(drill.IsLast);
    }

    [Fact]
    public void TheBestMoveSolvesItStraightAway()
    {
        var drill = new MistakeDrill(ScholarsMate(), Color.Black);
        Assert.False(drill.Try(Uci(drill, "g7g6")));
        Assert.Equal(DrillState.Solved, drill.State);
        Assert.Equal(1, drill.Solved);
        Assert.Equal("g6 is the best move.", drill.Message);
        Assert.False(drill.Next()); // that was the only one
    }

    [Fact]
    public void OtherMovesAreCheckedByTheEngine()
    {
        var drill = new MistakeDrill(ScholarsMate(), Color.Black);

        // A move that still loses to mate is wrong; the player tries again.
        var a6 = Uci(drill, "a7a6");
        Assert.True(drill.Try(a6));
        Assert.Equal(DrillState.Checking, drill.State);
        Assert.Equal(a6, drill.ShownMove);
        drill.Check(a6, EngineScore.MateIn(1));
        Assert.Equal(DrillState.Wrong, drill.State);
        Assert.Null(drill.ShownMove);
        Assert.Equal("a6 isn't it. Try again.", drill.Message);

        // A move about as good as the engine's counts.
        var qe7 = Uci(drill, "d8e7");
        Assert.True(drill.Try(qe7));
        drill.Check(qe7, EngineScore.Centipawns(60));
        Assert.Equal(DrillState.Solved, drill.State);
        Assert.Equal("Qe7 works too: it keeps the advantage.", drill.Message);
        Assert.Equal(1, drill.Solved);

        // Once solved, more tries are ignored.
        Assert.False(drill.Try(Uci(drill, "g7g6")));
        Assert.Equal(1, drill.Solved);
    }

    [Fact]
    public void ShowingTheAnswerDoesNotCount()
    {
        var drill = new MistakeDrill(ScholarsMate(), Color.Black);
        drill.Reveal();
        Assert.Equal(DrillState.Solved, drill.State);
        Assert.Equal("The best move was g6.", drill.Message);
        Assert.Equal(Uci(drill, "g7g6"), drill.ShownMove);
        Assert.Equal(0, drill.Solved);
    }
}

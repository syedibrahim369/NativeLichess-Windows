using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.Puzzles;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Chess.Tests;

public class PuzzleTests
{
    private static PuzzleResponse Make(string pgn, params string[] solution) =>
        new(new PuzzleGame("game1", pgn, null, null, null, true),
            new PuzzleInfo("abc12", 1500, 1000, [.. solution], ["fork"], null));

    private static Move Uci(PuzzleSession s, string uci) => s.Line.Current.ParseUci(uci)!.Value;

    [Fact]
    public void SetsUpThePuzzlePosition()
    {
        var s = PuzzleSession.Create(Make("e4 e5 Nf3 Nc6", "f1c4", "g8f6", "f3g5"));
        Assert.Equal(4, s.StartPly);
        Assert.Equal(ChessColor.White, s.PlayerColor);
        Assert.True(s.IsPlayersTurn);
        Assert.Equal(PuzzleFeedback.YourTurn, s.Feedback);
    }

    [Fact]
    public void CorrectMovesGetRepliesUntilSolved()
    {
        var s = PuzzleSession.Create(Make("e4 e5 Nf3 Nc6", "f1c4", "g8f6", "f3g5"));
        Assert.Equal(PuzzleMoveResult.Correct, s.TryMove(Uci(s, "f1c4")));
        Assert.False(s.IsPlayersTurn);
        Assert.Equal("g8f6", s.PlayReply()!.Value.ToUci());
        Assert.Equal(PuzzleFeedback.YourTurn, s.Feedback);
        Assert.Equal(PuzzleMoveResult.Solved, s.TryMove(Uci(s, "f3g5")));
        Assert.True(s.Won);
        Assert.Null(s.PlayReply());
    }

    [Fact]
    public void WrongMoveIsNotPlayedAndCountsAsFailed()
    {
        var s = PuzzleSession.Create(Make("e4 e5 Nf3 Nc6", "f1c4", "g8f6", "f3g5"));
        Assert.Equal(PuzzleMoveResult.Wrong, s.TryMove(Uci(s, "d2d4")));
        Assert.Equal(4, s.Line.PlyCount);
        Assert.True(s.IsPlayersTurn); // can try again
        s.TryMove(Uci(s, "f1c4"));
        s.PlayReply();
        Assert.Equal(PuzzleMoveResult.Solved, s.TryMove(Uci(s, "f3g5")));
        Assert.False(s.Won);
    }

    [Fact]
    public void AnyCheckmateSolvesIt()
    {
        // After 1. e4 e5 2. Bc4 Nc6 3. Qh5 Nf6, Qxf7# is the only mate; list a different "solution".
        var s = PuzzleSession.Create(Make("e4 e5 Bc4 Nc6 Qh5 Nf6", "h5f7"));
        Assert.Equal(PuzzleMoveResult.Solved, s.TryMove(Uci(s, "h5f7")));
        Assert.True(s.Won);

        var other = PuzzleSession.Create(Make("e4 e5 Bc4 Nc6 Qh5 Nf6", "c4f7"));
        Assert.Equal(PuzzleMoveResult.Solved, other.TryMove(Uci(other, "h5f7")));
    }

    [Fact]
    public void HintAndSolution()
    {
        var s = PuzzleSession.Create(Make("e4 e5 Nf3 Nc6", "f1c4", "g8f6", "f3g5"));
        Assert.Equal(Squares.Parse("f1"), s.ShowHint());
        Assert.True(s.Failed);

        int shown = 0;
        while (s.RevealNext() is not null) shown++;
        Assert.Equal(3, shown);
        Assert.Equal(PuzzleFeedback.SolutionShown, s.Feedback);
        Assert.True(s.IsFinished);
        Assert.False(s.Won);
        Assert.Equal(7, s.Line.PlyCount);
    }

    [Fact]
    public void BadPgnIsReported()
    {
        Assert.Throws<FormatException>(() => PuzzleSession.Create(Make("e4 e5 Ke3??", "a2a3")));
    }

    [Theory]
    [InlineData("discoveredAttack", "Discovered attack")]
    [InlineData("mateIn2", "Mate in 2")]
    [InlineData("someNewTheme", "Some new theme")]
    [InlineData("attackingF2F7", "Attacking f2 or f7")]
    public void ThemeNames(string id, string name) => Assert.Equal(name, PuzzleThemes.Pretty(id));
}

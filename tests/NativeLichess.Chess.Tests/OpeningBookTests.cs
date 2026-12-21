using NativeLichess.Chess;
using NativeLichess.Lichess.Openings;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class OpeningBookTests
{
    private static Game Play(params string[] sans)
    {
        var game = new Game();
        foreach (string san in sans) game.Play(game.Positions[^1].ParseSan(san) ?? throw new ArgumentException(san));
        return game;
    }

    [Fact]
    public void LoadsEveryLineOfTheList()
    {
        // 3,869 lines; a few reach the same position as another, so slightly fewer positions.
        Assert.InRange(OpeningBook.Count, 3700, 3869);
    }

    [Fact]
    public void NamesTheOpeningAsTheMovesArePlayed()
    {
        Assert.Null(OpeningBook.ForGame(new Game()));
        var e4 = Play("e4");
        Assert.Equal(new Opening("B00", "King's Pawn Game"), OpeningBook.ForGame(e4));

        var italian = Play("e4", "e5", "Nf3", "Nc6", "Bc4", "Bc5");
        var opening = OpeningBook.ForGame(italian)!;
        Assert.Equal("C50", opening.Eco);
        Assert.Equal("Italian Game", opening.Family);
        Assert.Equal("Giuoco Piano", opening.Variation);
        // Part way through, it's what was known by then.
        Assert.Equal("King's Knight Opening", OpeningBook.ForGame(italian, ply: 3)!.Name);
    }

    [Fact]
    public void KeepsTheNameAfterTheBookEnds()
    {
        var game = Play("e4", "e6", "d4", "d5", "a3", "h6", "h3", "a6");
        Assert.StartsWith("French Defense", OpeningBook.ForGame(game)!.Name);
        Assert.Null(OpeningBook.Lookup(game.Positions[^1]));
    }

    [Fact]
    public void RecognisesTranspositions()
    {
        // The Queen's Gambit Declined, reached by 1. c4 e6 2. Nc3 d5 3. d4 instead of 1. d4 d5 2. c4 e6 3. Nc3.
        var main = Play("d4", "d5", "c4", "e6", "Nc3");
        var transposed = Play("c4", "e6", "Nc3", "d5", "d4");
        Assert.NotNull(OpeningBook.ForGame(main));
        Assert.Equal(OpeningBook.ForGame(main), OpeningBook.ForGame(transposed));
    }

    [Fact]
    public void Chess960HasNoOpenings()
    {
        var game = new Game(NativeLichess.Lichess.Engine.OfflineGame.Chess960Start(0));
        Assert.Null(OpeningBook.ForGame(game));
    }
}

using NativeLichess.Chess;

namespace NativeLichess.Chess.Tests;

public class PgnTests
{
    private const string Sample = """
        [Event "Casual game"]
        [Site "https://lichess.org/abcdefgh"]
        [White "Alice"]
        [Black "Bob"]
        [Result "1-0"]

        1. e4 { [%clk 0:10:00] } 1... e5 2. Nf3 $1 Nc6 (2... d6 3. d4 (3. Bc4) exd4) 3. Bb5 a6
        ; a line comment
        4. Ba4 Nf6 5. O-O Be7 6. Re1 b5 7. Bb3 d6 8. c3 O-O 1-0
        """;

    [Fact]
    public void ParsesMainLineSkippingCommentsAndVariations()
    {
        var game = Pgn.Parse(Sample);
        Assert.Equal(16, game.PlyCount);
        Assert.Equal("O-O", game.SanMoves[^1]);
        Assert.Equal("Alice", game.Headers["White"]);
        Assert.Equal("1-0", game.Headers["Result"]);
    }

    [Fact]
    public void ParsesAPgnPastedOnOneLine()
    {
        var game = Pgn.Parse("[White \"Paul Morphy\"] [Black \"Duke Karl\"] 1.e4 e5 2.Nf3 d6 1-0");
        Assert.Equal(4, game.PlyCount);
        Assert.Equal("Paul Morphy", game.Headers["White"]);
        Assert.Equal("Duke Karl", game.Headers["Black"]);
    }

    [Fact]
    public void RoundTrips()
    {
        var game = Pgn.Parse(Sample);
        string written = game.ToPgn();
        Assert.StartsWith("[Event \"Casual game\"]\n[Site \"https://lichess.org/abcdefgh\"]\n[Date \"?\"]", written);
        Assert.Contains("1. e4 e5 2. Nf3 Nc6 3. Bb5 a6", written);
        Assert.Contains("8. c3", written);
        Assert.EndsWith("O-O 1-0\n", written);
        Assert.All(written.Split('\n'), line => Assert.True(line.Length <= 80));

        var again = Pgn.Parse(written);
        Assert.Equal(game.SanMoves, again.SanMoves);
    }

    [Fact]
    public void CustomStartPositionWithBlackToMove()
    {
        var game = new Game(Position.FromFen("4k3/8/8/8/8/8/4P3/4K3 b - - 0 12"));
        game.TryPlaySan("Kd7");
        game.TryPlaySan("e4");
        string pgn = game.ToPgn();
        Assert.Contains("[SetUp \"1\"]", pgn);
        Assert.Contains("[FEN \"4k3/8/8/8/8/8/4P3/4K3 b - - 0 12\"]", pgn);
        Assert.Contains("12... Kd7 13. e4 *", pgn);
        Assert.Equal(game.SanMoves, Pgn.Parse(pgn).SanMoves);
    }

    [Fact]
    public void RejectsUnsupportedVariantsAndIllegalMoves()
    {
        Assert.Throws<NotSupportedException>(() => Pgn.Parse("[Variant \"Atomic\"]\n\n1. e4 *"));
        Assert.Throws<FormatException>(() => Pgn.Parse("1. e4 e5 2. Ke3 *"));
    }

    [Fact]
    public void Chess960Pgn()
    {
        string pgn = """
            [Variant "Chess960"]
            [FEN "1r2k2r/8/8/8/8/8/8/1R2K1R1 w GBhb - 0 1"]

            1. O-O O-O-O *
            """;
        var game = Pgn.Parse(pgn);
        Assert.True(game.StartPosition.IsChess960);
        Assert.Equal(2, game.PlyCount);
        Assert.Equal("1R3RK1", game.Positions[1].BoardFen().Split('/')[7]);
        Assert.Equal("2kr3r", game.Positions[2].BoardFen().Split('/')[0]);
        Assert.Equal("e1g1", game.Moves[0].ToUci());
        Assert.Equal("e1g1", game.Moves[0].ToUci(chess960: true));
    }

    [Fact]
    public void SplitsAFileIntoGames()
    {
        const string file = """
            [Event "Casual"]
            [White "A"]
            [Black "B"]
            [Date "2024.03.??"]

            1. e4 e5 2. Nf3 1-0

            [Event "Casual"]
            [White "C"]
            [Black "D"]

            1. d4 d5 0-1
            [White "E"]
            1. c4 *
            """;
        var games = Pgn.SplitGames(file);
        Assert.Equal(3, games.Count);
        Assert.Equal(3, Pgn.Parse(games[0]).PlyCount);
        Assert.Equal("D", Pgn.Parse(games[1]).Headers["Black"]);
        Assert.Equal(1, Pgn.Parse(games[2]).PlyCount);
        Assert.Equal("A – B (Casual, 2024.03)", Pgn.Describe(games[0]));
        Assert.Equal("E – ?", Pgn.Describe(games[2]));

        Assert.Single(Pgn.SplitGames("1. e4 e5"));
        // A wrapped comment line that starts with a bracket is not a new game.
        Assert.Single(Pgn.SplitGames("[White \"A\"]\n\n1. e4 {Good\n[%clk 0:03:00]} e5 *"));
        Assert.Empty(Pgn.SplitGames("  \n "));
    }

    [Fact]
    public void KeepsMainLineCommentsAndWritesThemBack()
    {
        const string pgn = """
            [Event "Study: Chapter 1"]

            { The Italian. } 1. e4 { [%clk 0:03:00] Best by test. } 1... e5 ( 1... c5 { Sicilian } ) 2. Nf3 { [%eval 0.3] } Nc6 3. Bc4 *
            """;
        var game = Pgn.Parse(pgn);
        Assert.Equal(5, game.PlyCount);
        Assert.Equal("The Italian.", game.Comments[0]);
        Assert.Equal("Best by test.", game.Comments[1]);
        Assert.False(game.Comments.ContainsKey(2)); // the variation's comment is skipped
        Assert.False(game.Comments.ContainsKey(3)); // only an eval command

        string written = game.ToPgn();
        Assert.Contains("{The Italian.} 1. e4 {Best by test.} 1... e5 2. Nf3 Nc6 3. Bc4 *", written);
        var again = Pgn.Parse(written);
        Assert.Equal(game.Comments, again.Comments);

        game.TruncateTo(0);
        Assert.Equal(["The Italian."], game.Comments.Values);
    }
}
